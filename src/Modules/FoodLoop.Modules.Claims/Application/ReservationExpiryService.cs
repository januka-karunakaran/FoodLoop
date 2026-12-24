using System.Text.Json;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Claims.Application;

public interface IReservationExpiryService
{
    Task<int> ProcessExpiredReservationsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Expires elapsed claim reservations atomically and releases offer inventory idempotently.
/// </summary>
public sealed class ReservationExpiryService(
    IReservationExpiryRepository expiryRepository,
    IClaimDecisionRepository decisionRepository,
    IOfferInventoryReservationStore reservationStore,
    TimeProvider timeProvider) : IReservationExpiryService
{
    public static readonly Guid SystemActorId = new("00000000-0000-0000-0000-000000000001");
    public const int DefaultBatchSize = 100;

    public async Task<int> ProcessExpiredReservationsAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var candidateIds = await expiryRepository.FindExpiredClaimIdsAsync(now, DefaultBatchSize, cancellationToken);
        var expiredCount = 0;

        foreach (var claimId in candidateIds)
        {
            var outcome = await decisionRepository.ExecuteDecisionAsync<bool>(
                claimId,
                (claim, reservation, ct) =>
                {
                    if (claim.Status is not (ClaimStatus.Reserved or ClaimStatus.Accepted)
                        || reservation.Status != ReservationStatus.Active
                        || !ClaimDeadlinePolicy.IsReservationExpired(claim.HoldExpiresAtUtc, claim.PickupDeadlineUtc, now))
                    {
                        return Task.FromResult(Result.Failure<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                            new Error("claims.already_processed", "Claim reservation is no longer eligible for expiry.")));
                    }

                    var prevStatus = claim.Status;
                    var expireResult = claim.MarkExpired(reservation, SystemActorId, now);
                    if (expireResult.IsFailure)
                    {
                        return Task.FromResult(Result.Failure<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                            expireResult.Error));
                    }

                    var audit = ClaimAuditRecord.Create(
                        claim.Id,
                        claim.OfferId,
                        null,
                        "ReservationExpired",
                        prevStatus,
                        ClaimStatus.Expired,
                        claim.ClaimedQuantity,
                        $"Expired reservation for claim {claim.Id:N} and released {claim.ClaimedQuantity} {claim.UnitCode}.",
                        now);

                    var outbox = ClaimOutboxEvent.Create(
                        claim.Id,
                        claim.OfferId,
                        "ReservationExpired",
                        JsonSerializer.Serialize(new
                        {
                            claimId = claim.Id,
                            offerId = claim.OfferId,
                            donorOrganizationId = claim.DonorOrganizationId,
                            recipientOrganizationId = claim.RecipientOrganizationId,
                            releasedQuantity = claim.ClaimedQuantity,
                            expiredAtUtc = now
                        }),
                        now);

                    Func<Task<Result>> releaseOfferInventory = async () =>
                    {
                        var rel = await reservationStore.ReleaseWithRowLockAsync(
                            claim.OfferId,
                            claim.ClaimedQuantity,
                            SystemActorId,
                            now,
                            ct);

                        return rel.IsFailure ? Result.Failure(rel.Error) : Result.Success();
                    };

                    return Task.FromResult(Result.Success<(bool, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        (true, audit, outbox, releaseOfferInventory)));
                },
                cancellationToken);

            if (outcome.IsSuccess && outcome.Value)
            {
                expiredCount++;
            }
        }

        return expiredCount;
    }
}
