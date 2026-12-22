using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Queries discoverable surplus food offers from the Offers schema using PostGIS spatial predicates while masking private pickup addresses.
/// </summary>
public sealed class OfferDiscoveryReadSource(OffersDbContext dbContext) : IOfferDiscoveryReadSource
{
    public async Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
        OfferDiscoveryQuery query,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var baseQuery = dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => o.Status == FoodOfferStatus.Published || o.Status == FoodOfferStatus.PartiallyReserved)
            .Where(o => (o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity) > 0m)
            .Where(o => o.ExpiresAtUtc != null && o.ExpiresAtUtc > utcNow)
            .Where(o => o.PickupWindowEndUtc != null && o.PickupWindowEndUtc > utcNow)
            .Where(o => o.BestBeforeUtc == null || o.BestBeforeUtc > utcNow)
            .Where(o => o.DonorSafetyAttestationConfirmed);

        Point? origin = null;
        if (query.Latitude.HasValue && query.Longitude.HasValue)
        {
            origin = new Point(query.Longitude.Value, query.Latitude.Value) { SRID = 4326 };
            if (query.RadiusMeters.HasValue)
            {
                var radius = query.RadiusMeters.Value;
                baseQuery = baseQuery.Where(o =>
                    o.PickupLocation != null && o.PickupLocation.IsWithinDistance(origin, radius));
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Category)
            && Enum.TryParse<FoodCategory>(query.Category.Trim(), ignoreCase: true, out var category))
        {
            baseQuery = baseQuery.Where(o => o.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(query.Unit)
            && Enum.TryParse<MeasurementUnit>(query.Unit.Trim(), ignoreCase: true, out var unit))
        {
            baseQuery = baseQuery.Where(o => o.Unit == unit);
        }

        if (query.MinAvailableQuantity.HasValue)
        {
            var minQty = query.MinAvailableQuantity.Value;
            baseQuery = baseQuery.Where(o => (o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity) >= minQty);
        }

        if (query.MaxAvailableQuantity.HasValue)
        {
            var maxQty = query.MaxAvailableQuantity.Value;
            baseQuery = baseQuery.Where(o => (o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity) <= maxQty);
        }

        if (query.PickupAfterUtc.HasValue)
        {
            var after = query.PickupAfterUtc.Value;
            baseQuery = baseQuery.Where(o => o.PickupWindowEndUtc != null && o.PickupWindowEndUtc > after);
        }

        if (query.PickupBeforeUtc.HasValue)
        {
            var before = query.PickupBeforeUtc.Value;
            baseQuery = baseQuery.Where(o => o.PickupWindowStartUtc != null && o.PickupWindowStartUtc < before);
        }

        if (!string.IsNullOrWhiteSpace(query.StorageCondition)
            && Enum.TryParse<StorageCondition>(query.StorageCondition.Trim(), ignoreCase: true, out var storage))
        {
            baseQuery = baseQuery.Where(o => o.StorageCondition == storage);
        }

        var rows = await baseQuery
            .OrderBy(o => o.ExpiresAtUtc)
            .ThenBy(o => o.Id)
            .Select(o => new
            {
                o.Id,
                o.DonorOrganizationId,
                o.Title,
                o.Description,
                CategoryCode = o.Category.ToString(),
                UnitCode = o.Unit.ToString(),
                Status = o.Status.ToString(),
                AvailableQuantity = o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity,
                o.PickupWindowStartUtc,
                o.PickupWindowEndUtc,
                o.ExpiresAtUtc,
                o.PickupCity,
                o.PickupDistrict,
                o.PickupLatitude,
                o.PickupLongitude,
                StorageCondition = o.StorageCondition.HasValue ? o.StorageCondition.Value.ToString() : null,
                o.AllergenInfo,
                o.PreparedAtUtc,
                o.BestBeforeUtc,
                o.DonorSafetyAttestationConfirmed,
                RawDistanceMeters = origin != null && o.PickupLocation != null
                    ? (double?)o.PickupLocation.Distance(origin)
                    : null
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new OfferDiscoveryCandidate(
                r.Id,
                r.DonorOrganizationId,
                r.Title,
                r.Description,
                r.CategoryCode,
                r.UnitCode,
                r.Status,
                r.AvailableQuantity,
                r.PickupWindowStartUtc,
                r.PickupWindowEndUtc,
                r.ExpiresAtUtc,
                r.PickupCity,
                r.PickupDistrict,
                r.PickupLatitude.HasValue ? Math.Round(r.PickupLatitude.Value, 2, MidpointRounding.AwayFromZero) : null,
                r.PickupLongitude.HasValue ? Math.Round(r.PickupLongitude.Value, 2, MidpointRounding.AwayFromZero) : null,
                r.StorageCondition,
                r.AllergenInfo,
                r.PreparedAtUtc,
                r.BestBeforeUtc,
                r.DonorSafetyAttestationConfirmed,
                r.RawDistanceMeters.HasValue
                    ? Math.Round(r.RawDistanceMeters.Value / 50.0, MidpointRounding.AwayFromZero) * 50.0
                    : null))
            .ToList();
    }

    public async Task<OfferDiscoveryCandidate?> GetPublicCandidateByIdAsync(
        Guid offerId,
        double? originLatitude,
        double? originLongitude,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        Point? origin = originLatitude.HasValue && originLongitude.HasValue
            ? new Point(originLongitude.Value, originLatitude.Value) { SRID = 4326 }
            : null;

        var row = await dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => o.Id == offerId)
            .Where(o => o.Status == FoodOfferStatus.Published || o.Status == FoodOfferStatus.PartiallyReserved)
            .Where(o => (o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity) > 0m)
            .Where(o => o.ExpiresAtUtc != null && o.ExpiresAtUtc > utcNow)
            .Where(o => o.PickupWindowEndUtc != null && o.PickupWindowEndUtc > utcNow)
            .Where(o => o.BestBeforeUtc == null || o.BestBeforeUtc > utcNow)
            .Where(o => o.DonorSafetyAttestationConfirmed)
            .Select(o => new
            {
                o.Id,
                o.DonorOrganizationId,
                o.Title,
                o.Description,
                CategoryCode = o.Category.ToString(),
                UnitCode = o.Unit.ToString(),
                Status = o.Status.ToString(),
                AvailableQuantity = o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity,
                o.PickupWindowStartUtc,
                o.PickupWindowEndUtc,
                o.ExpiresAtUtc,
                o.PickupCity,
                o.PickupDistrict,
                o.PickupLatitude,
                o.PickupLongitude,
                StorageCondition = o.StorageCondition.HasValue ? o.StorageCondition.Value.ToString() : null,
                o.AllergenInfo,
                o.PreparedAtUtc,
                o.BestBeforeUtc,
                o.DonorSafetyAttestationConfirmed,
                RawDistanceMeters = origin != null && o.PickupLocation != null
                    ? (double?)o.PickupLocation.Distance(origin)
                    : null
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        return new OfferDiscoveryCandidate(
            row.Id,
            row.DonorOrganizationId,
            row.Title,
            row.Description,
            row.CategoryCode,
            row.UnitCode,
            row.Status,
            row.AvailableQuantity,
            row.PickupWindowStartUtc,
            row.PickupWindowEndUtc,
            row.ExpiresAtUtc,
            row.PickupCity,
            row.PickupDistrict,
            row.PickupLatitude.HasValue ? Math.Round(row.PickupLatitude.Value, 2, MidpointRounding.AwayFromZero) : null,
            row.PickupLongitude.HasValue ? Math.Round(row.PickupLongitude.Value, 2, MidpointRounding.AwayFromZero) : null,
            row.StorageCondition,
            row.AllergenInfo,
            row.PreparedAtUtc,
            row.BestBeforeUtc,
            row.DonorSafetyAttestationConfirmed,
            row.RawDistanceMeters.HasValue
                ? Math.Round(row.RawDistanceMeters.Value / 50.0, MidpointRounding.AwayFromZero) * 50.0
                : null);
    }
}
