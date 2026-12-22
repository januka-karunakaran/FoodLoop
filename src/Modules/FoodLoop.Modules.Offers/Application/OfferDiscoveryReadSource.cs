using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Queries discoverable surplus food offers from the Offers schema while masking private pickup addresses and creator IDs.
/// </summary>
public sealed class OfferDiscoveryReadSource(OffersDbContext dbContext) : IOfferDiscoveryReadSource
{
    public async Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => o.Status == FoodOfferStatus.Published || o.Status == FoodOfferStatus.PartiallyReserved)
            .Where(o => (o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity) > 0m)
            .Where(o => o.ExpiresAtUtc != null && o.ExpiresAtUtc > utcNow)
            .Where(o => o.PickupWindowEndUtc != null && o.PickupWindowEndUtc > utcNow)
            .Where(o => o.BestBeforeUtc == null || o.BestBeforeUtc > utcNow)
            .Where(o => o.DonorSafetyAttestationConfirmed)
            .OrderBy(o => o.ExpiresAtUtc)
            .ThenBy(o => o.Id)
            .Select(o => new OfferDiscoveryCandidate(
                o.Id,
                o.DonorOrganizationId,
                o.Title,
                o.Description,
                o.Category.ToString(),
                o.Unit.ToString(),
                o.Status.ToString(),
                o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity,
                o.PickupWindowStartUtc,
                o.PickupWindowEndUtc,
                o.ExpiresAtUtc,
                o.PickupCity,
                o.PickupDistrict,
                o.PickupLatitude,
                o.PickupLongitude,
                o.StorageCondition.HasValue ? o.StorageCondition.Value.ToString() : null,
                o.AllergenInfo,
                o.PreparedAtUtc,
                o.BestBeforeUtc,
                o.DonorSafetyAttestationConfirmed,
                null))
            .ToListAsync(cancellationToken);

        return rows;
    }
}
