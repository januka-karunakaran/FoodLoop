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

    Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken);

    Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken);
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
}
