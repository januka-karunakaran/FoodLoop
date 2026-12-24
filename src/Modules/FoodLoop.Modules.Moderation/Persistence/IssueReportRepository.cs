using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Moderation.Persistence;

public interface IIssueReportRepository
{
    Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken);

    Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken);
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
