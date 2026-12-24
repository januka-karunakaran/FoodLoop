using System.Text.Json;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Expires any uncollected reservations tied to an expiring offer and releases their held quantities atomically.
/// </summary>
public sealed class OfferUncollectedReservationPolicy(
    ClaimsDbContext dbContext,
    IClaimDecisionRepository decisionRepository,
    IOfferInventoryReservationStore reservationStore) : IOfferUncollectedReservationPolicy
{
    public async Task<int> ReleaseUncollectedForOfferAsync(
        Guid offerId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var candidateIds = await dbContext.Claims
            .AsNoTracking()
            .Where(c => c.OfferId == offerId
                && (c.Status == ClaimStatus.Reserved
                    || c.Status == ClaimStatus.Accepted
                    || c.Status == ClaimStatus.PickupInProgress))
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var released = 0;
        foreach (var claimId in candidateIds)
        {
            var outcome = await decisionRepository.ExecuteDecisionAsync<bool>(
                claimId,
                (claim, reservation, ct) =>
                {
                    if (claim.Status is not (ClaimStatus.Reserved or ClaimStatus.Accepted or ClaimStatus.PickupInProgress)
                        || reservation.Status != ReservationStatus.Active)
                    {
                        return Task.FromResult(Result.Failure<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                            new Error("claims.already_processed", "Claim is already in a terminal state.")));
                    }

                    var prevStatus = claim.Status;
                    var expireResult = claim.MarkExpired(reservation, ReservationExpiryService.SystemActorId, utcNow);
                    if (expireResult.IsFailure)
                    {
                        return Task.FromResult(Result.Failure<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                            expireResult.Error));
                    }

                    var audit = ClaimAuditRecord.Create(
                        claim.Id,
                        claim.OfferId,
                        null,
                        "OfferExpiredUncollectedRelease",
                        prevStatus,
                        ClaimStatus.Expired,
                        claim.ClaimedQuantity,
                        $"Expired uncollected claim {claim.Id:N} upon offer expiry.",
                        utcNow);

                    var outbox = ClaimOutboxEvent.Create(
                        claim.Id,
                        claim.OfferId,
                        "ReservationExpired",
                        JsonSerializer.Serialize(new
                        {
                            claimId = claim.Id,
                            offerId = claim.OfferId,
                            releasedQuantity = claim.ClaimedQuantity,
                            expiredAtUtc = utcNow
                        }),
                        utcNow);

                    Func<Task<Result>> releaseOfferInventory = async () =>
                    {
                        var rel = await reservationStore.ReleaseWithRowLockAsync(
                            claim.OfferId,
                            claim.ClaimedQuantity,
                            ReservationExpiryService.SystemActorId,
                            utcNow,
                            ct);

                        return rel.IsFailure ? Result.Failure(rel.Error) : Result.Success();
                    };

                    return Task.FromResult(Result.Success<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        (true, audit, outbox, releaseOfferInventory)));
                },
                cancellationToken);

            if (outcome.IsSuccess && outcome.Value)
            {
                released++;
            }
        }

        return released;
    }
}
