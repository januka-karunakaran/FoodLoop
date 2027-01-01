using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Moderation.Application;

/// <summary>
/// Moderation-backed implementation of <see cref="IModerationMetricsReadSource"/> with explicit denominator documentation.
/// </summary>
public sealed class ModerationMetricsReadSource(ModerationDbContext dbContext) : IModerationMetricsReadSource
{
    public const string ResolutionDenominatorName = "TotalIssuesReportedInWindow";

    public async Task<SafetyReportResolutionMetricsDto> GetSafetyReportResolutionMetricsAsync(
        Guid? targetOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken)
    {
        var query = dbContext.IssueReports.AsNoTracking();

        if (targetOrganizationId.HasValue)
        {
            query = query.Where(i => i.TargetOrganizationId == targetOrganizationId.Value);
        }

        if (fromUtc.HasValue)
        {
            var start = fromUtc.Value.ToUniversalTime();
            query = query.Where(i => i.CreatedAtUtc >= start);
        }

        if (toUtc.HasValue)
        {
            var end = toUtc.Value.ToUniversalTime();
            query = query.Where(i => i.CreatedAtUtc < end);
        }

        var rows = await query
            .Select(i => new { i.Status, i.CreatedAtUtc, i.ResolvedAtUtc })
            .ToListAsync(cancellationToken);

        var total = rows.Count;
        var resolved = rows.Count(r => r.Status is IssueStatus.Resolved or IssueStatus.Dismissed);
        var openOrInProgress = total - resolved;
        decimal? resolutionRate = total == 0 ? null : decimal.Round((decimal)resolved / total, 4);

        var resolvedDurations = rows
            .Where(r => r.Status is IssueStatus.Resolved or IssueStatus.Dismissed && r.ResolvedAtUtc.HasValue)
            .Select(r => Math.Max(0d, (r.ResolvedAtUtc!.Value - r.CreatedAtUtc).TotalHours))
            .ToList();

        double? avgHours = resolvedDurations.Count == 0 ? null : Math.Round(resolvedDurations.Average(), 2);

        return new SafetyReportResolutionMetricsDto(
            total,
            resolved,
            openOrInProgress,
            resolutionRate,
            avgHours,
            ResolutionDenominatorName);
    }
}
