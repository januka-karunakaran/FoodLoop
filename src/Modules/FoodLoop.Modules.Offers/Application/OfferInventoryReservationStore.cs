using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Executes atomic offer inventory allocations and releases inside explicit transactions using PostgreSQL FOR UPDATE row locks.
/// </summary>
public sealed class OfferInventoryReservationStore(
    OffersDbContext dbContext,
    IOfferAuditLogger auditLogger) : IOfferInventoryReservationStore
{
    public async Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
        Guid offerId,
        decimal quantity,
        string? expectedUnitCode,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken,
        int? expectedConcurrencyVersion = null)
    {
        if (quantity <= 0m || decimal.Round(quantity, FoodOffer.QuantityScale) != quantity)
        {
            return Result.Failure<OfferReservationAllocationResult>(
                new Error("claims.invalid_quantity", "Claim quantity must be positive with at most 3 decimal places."));
        }

        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var offer = await dbContext.FoodOffers
                .FromSqlInterpolated($"SELECT * FROM offers.food_offers WHERE \"Id\" = {offerId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (offer is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error("offers.not_found", $"Offer '{offerId}' was not found."));
            }

            if (offer.Status is not (FoodOfferStatus.Published or FoodOfferStatus.PartiallyReserved))
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.offer_not_claimable", $"Offer '{offerId}' is in '{offer.Status}' status and cannot be claimed."));
            }

            if (!offer.ExpiresAtUtc.HasValue || offer.ExpiresAtUtc.Value <= utcNow
                || !offer.PickupWindowEndUtc.HasValue || offer.PickupWindowEndUtc.Value <= utcNow)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.offer_expired", $"Offer '{offerId}' has expired."));
            }

            if (!string.IsNullOrWhiteSpace(expectedUnitCode)
                && !string.Equals(offer.Unit.ToString(), expectedUnitCode.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.unit_mismatch", $"Offer unit is '{offer.Unit}', not '{expectedUnitCode}'."));
            }

            if (expectedConcurrencyVersion.HasValue && offer.ConcurrencyVersion != expectedConcurrencyVersion.Value)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error(
                        "claims.stale_offer_quantity",
                        "Offer quantity or state changed since it was last read. Refresh the offer and retry."));
            }

            if (quantity > offer.AvailableQuantity)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.insufficient_inventory", $"Requested {quantity} {offer.Unit}, but only {offer.AvailableQuantity} {offer.Unit} is available."));
            }

            var prevStatus = offer.Status;
            var prevReserved = offer.ReservedQuantity;
            offer.AllocateReservation(quantity, utcNow);

            auditLogger.Record(
                offer,
                actorAccountId,
                OfferAuditEventType.ReservationAllocated,
                prevStatus,
                offer.TotalQuantity,
                prevReserved,
                $"Allocated reservation of {quantity} {offer.Unit}.");

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return Result.Success(new OfferReservationAllocationResult(
                offer.Id,
                offer.DonorOrganizationId,
                offer.Unit.ToString(),
                offer.PickupWindowEndUtc.Value,
                offer.ExpiresAtUtc.Value,
                quantity,
                offer.AvailableQuantity));
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<OfferReservationAllocationResult>(
                new Error(
                    "claims.concurrent_conflict",
                    "Another claim updated this offer concurrently. Please retry with the latest offer state."));
        }
        catch (PostgresException pg) when (pg.SqlState is "40001" or "40P01")
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<OfferReservationAllocationResult>(
                new Error(
                    "claims.concurrent_conflict",
                    "Another claim updated this offer concurrently. Please retry with the latest offer state."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
        Guid offerId,
        decimal quantity,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        if (quantity <= 0m || decimal.Round(quantity, FoodOffer.QuantityScale) != quantity)
        {
            return Result.Failure<OfferReservationReleaseResult>(
                new Error("claims.invalid_quantity", "Release quantity must be positive with at most 3 decimal places."));
        }

        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var offer = await dbContext.FoodOffers
                .FromSqlInterpolated($"SELECT * FROM offers.food_offers WHERE \"Id\" = {offerId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (offer is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationReleaseResult>(
                    new Error("offers.not_found", $"Offer '{offerId}' was not found."));
            }

            if (quantity > offer.ReservedQuantity)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<OfferReservationReleaseResult>(
                    new Error("claims.release_exceeds_reserved", $"Cannot release {quantity} when only {offer.ReservedQuantity} is reserved."));
            }

            var prevStatus = offer.Status;
            var prevReserved = offer.ReservedQuantity;
            offer.ReleaseReservation(quantity, utcNow);

            auditLogger.Record(
                offer,
                actorAccountId,
                OfferAuditEventType.ReservationReleased,
                prevStatus,
                offer.TotalQuantity,
                prevReserved,
                $"Released reservation of {quantity} {offer.Unit}.");

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return Result.Success(new OfferReservationReleaseResult(
                offer.Id,
                quantity,
                offer.AvailableQuantity));
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<OfferReservationReleaseResult>(
                new Error(
                    "claims.concurrent_conflict",
                    "Another claim updated this offer concurrently. Please retry with the latest offer state."));
        }
        catch (PostgresException pg) when (pg.SqlState is "40001" or "40P01")
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<OfferReservationReleaseResult>(
                new Error(
                    "claims.concurrent_conflict",
                    "Another claim updated this offer concurrently. Please retry with the latest offer state."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
