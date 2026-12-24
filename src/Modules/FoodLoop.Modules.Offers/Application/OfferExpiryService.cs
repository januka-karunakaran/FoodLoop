using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

public interface IOfferExpiryService
{
    Task<int> ProcessExpiredOffersAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Expires elapsed offers atomically after releasing any uncollected reservations.
/// </summary>
public sealed class OfferExpiryService(
    OffersDbContext dbContext,
    IOfferAuditLogger auditLogger,
    TimeProvider timeProvider,
    IOfferUncollectedReservationPolicy? uncollectedPolicy = null) : IOfferExpiryService
{
    public static readonly Guid SystemActorId = new("00000000-0000-0000-0000-000000000001");
    public const int DefaultBatchSize = 100;

    public async Task<int> ProcessExpiredOffersAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var candidateIds = await dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => (o.Status == FoodOfferStatus.Published
                    || o.Status == FoodOfferStatus.PartiallyReserved
                    || o.Status == FoodOfferStatus.FullyReserved)
                && ((o.ExpiresAtUtc.HasValue && o.ExpiresAtUtc.Value <= now)
                    || (o.PickupWindowEndUtc.HasValue && o.PickupWindowEndUtc.Value <= now)))
            .OrderBy(o => o.PickupWindowEndUtc)
            .Take(DefaultBatchSize)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);

        var expiredCount = 0;

        foreach (var offerId in candidateIds)
        {
            if (uncollectedPolicy is not null)
            {
                await uncollectedPolicy.ReleaseUncollectedForOfferAsync(offerId, now, cancellationToken);
            }

            await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            try
            {
                var offer = await dbContext.FoodOffers
                    .FromSqlInterpolated($"SELECT * FROM offers.food_offers WHERE \"Id\" = {offerId} FOR UPDATE")
                    .SingleOrDefaultAsync(cancellationToken);

                if (offer is null
                    || offer.Status is not (FoodOfferStatus.Published or FoodOfferStatus.PartiallyReserved or FoodOfferStatus.FullyReserved))
                {
                    await tx.RollbackAsync(cancellationToken);
                    continue;
                }

                var isExpired = (offer.ExpiresAtUtc.HasValue && offer.ExpiresAtUtc.Value <= now)
                    || (offer.PickupWindowEndUtc.HasValue && offer.PickupWindowEndUtc.Value <= now);

                if (!isExpired)
                {
                    await tx.RollbackAsync(cancellationToken);
                    continue;
                }

                var prevStatus = offer.Status;
                var prevReserved = offer.ReservedQuantity;
                offer.MarkExpired(now);

                auditLogger.Record(
                    offer,
                    SystemActorId,
                    OfferAuditEventType.Expired,
                    prevStatus,
                    offer.TotalQuantity,
                    prevReserved,
                    "Offer expired by scheduled expiry handler.");

                await dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
                expiredCount++;
            }
            catch (Exception)
            {
                await tx.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                throw;
            }
        }

        return expiredCount;
    }
}
