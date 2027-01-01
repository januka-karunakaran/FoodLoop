using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Offers-backed implementation of <see cref="IOfferImpactReadSource"/> using half-open [fromUtc, toUtc) UTC boundaries.
/// </summary>
public sealed class OfferImpactReadSource(OffersDbContext dbContext) : IOfferImpactReadSource
{
    public async Task<OfferImpactCountsDto> GetOfferImpactCountsAsync(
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

        var totalPublished = await query.CountAsync(cancellationToken);
        var completed = await query.CountAsync(o => o.Status == FoodOfferStatus.Completed, cancellationToken);

        return new OfferImpactCountsDto(totalPublished, completed);
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPublishedOfferTimestampsAsync(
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
            .Select(o => new { o.Id, PublishedAt = o.PublishedAtUtc ?? o.CreatedAtUtc })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.Id, r => r.PublishedAt);
    }
}
