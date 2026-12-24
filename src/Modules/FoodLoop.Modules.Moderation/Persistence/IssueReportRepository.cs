using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Moderation.Persistence;

public interface IIssueReportRepository
{
    Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken);

    Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken);

    Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken);

    Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(
        IssueStatus? status,
        IssueType? issueType,
        IssueTargetKind? targetKind,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(
        Guid issueId,
        CancellationToken cancellationToken);

    Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken);

    Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken);

    Task<Result<T>> ExecuteWithRowLockAsync<T>(
        Guid issueId,
        Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action,
        CancellationToken cancellationToken);
}

/// <summary>
/// EF Core repository for persisting issue reports and append-only moderation audit records.
/// </summary>
public sealed class IssueReportRepository(ModerationDbContext dbContext) : IIssueReportRepository
{
    public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
        => dbContext.IssueReports
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == issueId, cancellationToken);

    public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
        => dbContext.IssueReports
            .AsNoTracking()
            .AnyAsync(r =>
                r.ReporterAccountId == reporterAccountId
                && r.OfferId == offerId
                && r.TargetKind == IssueTargetKind.Offer
                && (r.Status == IssueStatus.Open || r.Status == IssueStatus.UnderReview),
                cancellationToken);

    public Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
        => dbContext.IssueReports
            .AsNoTracking()
            .CountAsync(r => r.ReporterAccountId == reporterAccountId && r.CreatedAtUtc >= sinceUtc, cancellationToken);

    public Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken)
        => dbContext.IssueEvidences
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == evidenceId && e.IssueReportId == issueId, cancellationToken);

    public async Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(
        IssueStatus? status,
        IssueType? issueType,
        IssueTargetKind? targetKind,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = dbContext.IssueReports.AsNoTracking();

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        if (issueType.HasValue)
        {
            query = query.Where(r => r.IssueType == issueType.Value);
        }

        if (targetKind.HasValue)
        {
            query = query.Where(r => r.TargetKind == targetKind.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(
        Guid issueId,
        CancellationToken cancellationToken)
    {
        var report = await dbContext.IssueReports
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == issueId, cancellationToken);

        if (report is null)
        {
            return null;
        }

        var evidences = await dbContext.IssueEvidences
            .AsNoTracking()
            .Where(e => e.IssueReportId == issueId)
            .OrderBy(e => e.UploadedAtUtc)
            .ToListAsync(cancellationToken);

        var audits = await dbContext.IssueAuditRecords
            .AsNoTracking()
            .Where(a => a.IssueReportId == issueId)
            .OrderBy(a => a.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        return (report, evidences, audits);
    }

    public async Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.IssueEvidences.Add(evidence);
            dbContext.IssueAuditRecords.Add(auditRecord);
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

    public async Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.IssueReports.Add(report);
            dbContext.IssueAuditRecords.Add(auditRecord);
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

    public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
        Guid issueId,
        Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var issue = await dbContext.IssueReports
                .FromSqlInterpolated($"SELECT * FROM moderation.issue_reports WHERE \"Id\" = {issueId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (issue is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<T>(new Error("moderation.not_found", "Issue report was not found."));
            }

            var outcome = await action(issue, cancellationToken);
            if (outcome.IsFailure)
            {
                await tx.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return Result.Failure<T>(outcome.Error);
            }

            dbContext.IssueAuditRecords.Add(outcome.Value.Audit);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Result.Success(outcome.Value.Value);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<T>(new Error("moderation.concurrent_conflict", "Issue report was modified concurrently. Please retry."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
