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
