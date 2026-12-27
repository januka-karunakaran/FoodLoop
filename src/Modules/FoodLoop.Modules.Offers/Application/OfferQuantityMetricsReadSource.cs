using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Offers-backed implementation of <see cref="IQuantityMetricsReadSource"/> aggregating quantities by unit without double counting.
/// </summary>
public sealed class OfferQuantityMetricsReadSource(OffersDbContext dbContext) : IQuantityMetricsReadSource
{
    public async Task<IReadOnlyList<UnitQuantityMetricsDto>> GetQuantityMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var query = dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => o.Status != FoodOfferStatus.Draft);

        if (donorOrganizationId.HasValue)
        {
            query = query.Where(o => o.DonorOrganizationId == donorOrganizationId.Value);
        }

        if (fromUtc.HasValue)
        {
            var start = fromUtc.Value.ToUniversalTime();
            query = query.Where(o => (o.PublishedAtUtc ?? o.CreatedAtUtc) >= start);
        }

        if (toUtc.HasValue)
        {
            var end = toUtc.Value.ToUniversalTime();
            query = query.Where(o => (o.PublishedAtUtc ?? o.CreatedAtUtc) < end);
        }

        var rows = await query
            .Select(o => new OfferQuantityRow(
                o.Unit,
                o.Status,
                o.TotalQuantity,
                o.ReservedQuantity,
                o.CollectedQuantity))
            .ToListAsync(cancellationToken);

        return AggregateByUnit(rows);
    }

    public static IReadOnlyList<UnitQuantityMetricsDto> AggregateByUnit(IEnumerable<OfferQuantityRow> rows)
    {
        return rows
            .GroupBy(r => r.Unit.ToString(), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                decimal offered = 0m;
                decimal available = 0m;
                decimal reserved = 0m;
                decimal collected = 0m;
                decimal expired = 0m;
                decimal cancelled = 0m;

                foreach (var r in g)
                {
                    offered += r.TotalQuantity;
                    collected += r.CollectedQuantity;

                    var uncollected = Math.Max(0m, r.TotalQuantity - r.CollectedQuantity);
                    switch (r.Status)
                    {
                        case FoodOfferStatus.Published:
                        case FoodOfferStatus.PartiallyReserved:
                        case FoodOfferStatus.FullyReserved:
                            reserved += r.ReservedQuantity;
                            available += Math.Max(0m, uncollected - r.ReservedQuantity);
                            break;
                        case FoodOfferStatus.Expired:
                            expired += uncollected;
                            break;
                        case FoodOfferStatus.Cancelled:
                        case FoodOfferStatus.RemovedByModeration:
                            cancelled += uncollected;
                            break;
                    }
                }

                return new UnitQuantityMetricsDto(
                    g.Key,
                    offered,
                    available,
                    reserved,
                    collected,
                    expired,
                    cancelled);
            })
            .ToList();
    }

    public sealed record OfferQuantityRow(
        MeasurementUnit Unit,
        FoodOfferStatus Status,
        decimal TotalQuantity,
        decimal ReservedQuantity,
        decimal CollectedQuantity);
}
