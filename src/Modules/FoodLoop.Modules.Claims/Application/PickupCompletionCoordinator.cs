using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Marks a claim collected and releases any uncollected excess inventory atomically inside a transaction.
/// </summary>
public sealed class PickupCompletionCoordinator(
    ClaimsDbContext dbContext,
    IOfferInventoryReservationStore reservationStore) : IPickupCompletionCoordinator
{
    public async Task<Result> CompleteClaimAndReconcileInventoryAsync(
        Guid claimId,
        Guid offerId,
        Guid pickupId,
        decimal actualCollectedQuantity,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var claim = await dbContext.Claims
                .FromSqlInterpolated($"SELECT * FROM claims.claims WHERE \"Id\" = {claimId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (claim is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure(new Error("claims.not_found", "Claim was not found."));
            }

            var reservation = await dbContext.InventoryReservations
                .FromSqlInterpolated($"SELECT * FROM claims.inventory_reservations WHERE \"ClaimId\" = {claimId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (reservation is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure(new Error("claims.reservation_not_active", "Claim reservation was not found."));
            }

            var prevStatus = claim.Status;
            var collectResult = claim.MarkCollected(reservation, actorAccountId, utcNow);
            if (collectResult.IsFailure)
            {
                await tx.RollbackAsync(cancellationToken);
                return collectResult;
            }

            if (actualCollectedQuantity < claim.ClaimedQuantity)
            {
                var excessQuantity = claim.ClaimedQuantity - actualCollectedQuantity;
                var releaseResult = await reservationStore.ReleaseWithRowLockAsync(
                    offerId,
                    excessQuantity,
                    actorAccountId,
                    utcNow,
                    cancellationToken);

                if (releaseResult.IsFailure)
                {
                    await tx.RollbackAsync(cancellationToken);
                    dbContext.ChangeTracker.Clear();
                    return Result.Failure(releaseResult.Error);
                }
            }

            dbContext.ClaimAuditRecords.Add(ClaimAuditRecord.Create(
                claim.Id,
                claim.OfferId,
                actorAccountId,
                "ClaimCollected",
                prevStatus,
                claim.Status,
                actualCollectedQuantity,
                $"Handover completed via pickup {pickupId:N}; collected {actualCollectedQuantity} of {claim.ClaimedQuantity} {claim.UnitCode}.",
                utcNow));

            dbContext.ClaimOutboxEvents.Add(ClaimOutboxEvent.Create(
                claim.Id,
                claim.OfferId,
                "ClaimCollected",
                $"{{\"claimId\":\"{claim.Id}\",\"pickupId\":\"{pickupId}\",\"collectedQuantity\":{actualCollectedQuantity}}}",
                utcNow));

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
