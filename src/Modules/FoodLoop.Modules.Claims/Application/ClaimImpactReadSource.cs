using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Claims-backed implementation of <see cref="IClaimImpactReadSource"/> using half-open [fromUtc, toUtc) UTC boundaries.
/// </summary>
public sealed class ClaimImpactReadSource(ClaimsDbContext dbContext) : IClaimImpactReadSource
{
    public async Task<ClaimImpactCountsDto> GetClaimImpactCountsAsync(
        Guid? donorOrganizationId,
        Guid? recipientOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var query = ApplyFilters(dbContext.Claims.AsNoTracking(), donorOrganizationId, recipientOrganizationId, fromUtc, toUtc);

        var statuses = await query.Select(c => c.Status).ToListAsync(cancellationToken);

        var total = statuses.Count;
        var collected = statuses.Count(s => s == ClaimStatus.Collected);
        var cancelled = statuses.Count(s => s is ClaimStatus.CancelledByDonor or ClaimStatus.CancelledByRecipient or ClaimStatus.Rejected);
        var expired = statuses.Count(s => s == ClaimStatus.Expired);

        return new ClaimImpactCountsDto(total, collected, cancelled, expired);
    }

    public async Task<IReadOnlyList<UnitQuantityMetricsDto>> GetRecipientQuantityMetricsAsync(
        Guid recipientOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var query = ApplyFilters(dbContext.Claims.AsNoTracking(), null, recipientOrganizationId, fromUtc, toUtc);

        var rows = await query
            .Select(c => new { c.UnitCode, c.Status, c.ClaimedQuantity })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.UnitCode, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                decimal offered = 0m;
                decimal reserved = 0m;
                decimal collected = 0m;
                decimal expired = 0m;
                decimal cancelled = 0m;

                foreach (var r in g)
                {
                    offered += r.ClaimedQuantity;
                    switch (r.Status)
                    {
                        case ClaimStatus.Reserved:
                        case ClaimStatus.Accepted:
                        case ClaimStatus.PickupInProgress:
                            reserved += r.ClaimedQuantity;
                            break;
                        case ClaimStatus.Collected:
                            collected += r.ClaimedQuantity;
                            break;
                        case ClaimStatus.Expired:
                            expired += r.ClaimedQuantity;
                            break;
                        case ClaimStatus.CancelledByDonor:
                        case ClaimStatus.CancelledByRecipient:
                        case ClaimStatus.Rejected:
                            cancelled += r.ClaimedQuantity;
                            break;
                    }
                }

                return new UnitQuantityMetricsDto(g.Key, offered, 0m, reserved, collected, expired, cancelled);
            })
            .ToList();
    }

    public async Task<CollectionDeadlineMetricsDto> GetCollectionDeadlineMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var query = ApplyFilters(dbContext.Claims.AsNoTracking(), donorOrganizationId, null, fromUtc, toUtc)
            .Where(c => c.Status == ClaimStatus.Collected && c.CollectedAtUtc.HasValue);

        var rows = await query
            .Select(c => new { CollectedAt = c.CollectedAtUtc!.Value, c.PickupDeadlineUtc })
            .ToListAsync(cancellationToken);

        var collectedCount = rows.Count;
        if (collectedCount == 0)
        {
            return new CollectionDeadlineMetricsDto(0, 0, 0, null);
        }

        var onTime = rows.Count(r => r.CollectedAt <= r.PickupDeadlineUtc);
        var late = collectedCount - onTime;
        var rate = decimal.Round((decimal)onTime / collectedCount, 4);

        return new CollectionDeadlineMetricsDto(collectedCount, onTime, late, rate);
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetFirstClaimTimestampsByOfferAsync(
        IReadOnlyCollection<Guid> offerIds,
        CancellationToken cancellationToken)
    {
        if (offerIds.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        var rows = await dbContext.Claims
            .AsNoTracking()
            .Where(c => offerIds.Contains(c.OfferId))
            .GroupBy(c => c.OfferId)
            .Select(g => new { OfferId = g.Key, FirstClaimAt = g.Min(c => c.CreatedAtUtc) })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.OfferId, r => r.FirstClaimAt);
    }

    public async Task<CancellationAndNoShowMetricsDto> GetCancellationAndNoShowMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        const string denominator = "TotalClaimsCreatedInWindow";
        var statuses = await ApplyFilters(dbContext.Claims.AsNoTracking(), donorOrganizationId, null, fromUtc, toUtc)
            .Select(c => c.Status)
            .ToListAsync(cancellationToken);

        var total = statuses.Count;
        var byDonor = statuses.Count(s => s == ClaimStatus.CancelledByDonor);
        var byRecipient = statuses.Count(s => s == ClaimStatus.CancelledByRecipient);
        var rejected = statuses.Count(s => s == ClaimStatus.Rejected);
        var expiredNoShow = statuses.Count(s => s == ClaimStatus.Expired);

        decimal? cancellationRate = total == 0 ? null : decimal.Round((decimal)(byDonor + byRecipient) / total, 4);
        decimal? noShowRate = total == 0 ? null : decimal.Round((decimal)expiredNoShow / total, 4);

        return new CancellationAndNoShowMetricsDto(
            total,
            byDonor,
            byRecipient,
            rejected,
            expiredNoShow,
            cancellationRate,
            noShowRate,
            denominator,
            denominator);
    }

    private static IQueryable<Claim> ApplyFilters(
        IQueryable<Claim> query,
        Guid? donorOrganizationId,
        Guid? recipientOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc)
    {
        if (donorOrganizationId.HasValue)
        {
            query = query.Where(c => c.DonorOrganizationId == donorOrganizationId.Value);
        }

        if (recipientOrganizationId.HasValue)
        {
            query = query.Where(c => c.RecipientOrganizationId == recipientOrganizationId.Value);
        }

        if (fromUtc.HasValue)
        {
            var start = fromUtc.Value.ToUniversalTime();
            query = query.Where(c => c.CreatedAtUtc >= start);
        }

        if (toUtc.HasValue)
        {
            var end = toUtc.Value.ToUniversalTime();
            query = query.Where(c => c.CreatedAtUtc < end);
        }

        return query;
    }
}
