using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Moderation.Persistence;

public interface IPlatformPolicyRepository
{
    Task<IReadOnlyList<PlatformPolicySetting>> ListAllAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<PolicyAuditRecord>> ListAuditByKeyAsync(string policyKey, CancellationToken cancellationToken);

    Task<Result<PlatformPolicySetting>> UpsertWithAuditAsync(
        PlatformPolicyDefaults.PolicyDefaultDefinition definition,
        string newValue,
        Guid adminAccountId,
        string reason,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}

/// <summary>
/// EF Core repository for platform policy overrides and append-only policy audit records.
/// </summary>
public sealed class PlatformPolicyRepository(ModerationDbContext dbContext) : IPlatformPolicyRepository
{
    public async Task<IReadOnlyList<PlatformPolicySetting>> ListAllAsync(CancellationToken cancellationToken)
        => await dbContext.PlatformPolicySettings
            .AsNoTracking()
            .OrderBy(p => p.PolicyKey)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PolicyAuditRecord>> ListAuditByKeyAsync(string policyKey, CancellationToken cancellationToken)
        => await dbContext.PolicyAuditRecords
            .AsNoTracking()
            .Where(a => a.PolicyKey == policyKey)
            .OrderByDescending(a => a.OccurredAtUtc)
            .ToListAsync(cancellationToken);

    public async Task<Result<PlatformPolicySetting>> UpsertWithAuditAsync(
        PlatformPolicyDefaults.PolicyDefaultDefinition definition,
        string newValue,
        Guid adminAccountId,
        string reason,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var existing = await dbContext.PlatformPolicySettings
                .FirstOrDefaultAsync(p => p.PolicyKey == definition.Key, cancellationToken);

            var prevValue = existing?.PolicyValue ?? definition.DefaultValue;
            if (existing is null)
            {
                existing = PlatformPolicySetting.CreateFromDefinition(definition, newValue, adminAccountId, utcNow);
                dbContext.PlatformPolicySettings.Add(existing);
            }
            else
            {
                existing.UpdateValue(newValue, adminAccountId, utcNow);
            }

            var audit = PolicyAuditRecord.Create(
                definition.Key,
                adminAccountId,
                prevValue,
                newValue,
                reason,
                utcNow);

            dbContext.PolicyAuditRecords.Add(audit);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Result.Success(existing);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<PlatformPolicySetting>(
                new Error("moderation.concurrent_conflict", "Policy setting was modified concurrently. Please retry."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
