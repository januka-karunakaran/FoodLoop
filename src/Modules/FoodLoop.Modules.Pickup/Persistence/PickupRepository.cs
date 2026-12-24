using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodLoop.Modules.Pickup.Persistence;

public interface IPickupRepository
{
    Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken);

    Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken);

    Task<Result> CreateAsync(PickupCollection pickup, PickupAuditRecord auditRecord, CancellationToken cancellationToken);

    Task<Result<T>> ExecuteWithRowLockAsync<T>(
        Guid pickupId,
        Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
        CancellationToken cancellationToken);

    Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
        Guid pickupId,
        Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
        CancellationToken cancellationToken);
}

/// <summary>
/// EF Core repository for persisting Pickup aggregates and append-only audit records.
/// </summary>
public sealed class PickupRepository(PickupDbContext dbContext) : IPickupRepository
{
    public Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken)
        => dbContext.Pickups
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pickupId, cancellationToken);

    public Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken)
        => dbContext.Pickups
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ClaimId == claimId, cancellationToken);

    public async Task<Result> CreateAsync(PickupCollection pickup, PickupAuditRecord auditRecord, CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Pickups.Add(pickup);
            dbContext.PickupAuditRecords.Add(auditRecord);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == "23505")
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure(new Error("pickup.already_exists", "A pickup record already exists for this claim."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
        Guid pickupId,
        Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var pickup = await dbContext.Pickups
                .FromSqlInterpolated($"SELECT * FROM pickup.pickups WHERE \"Id\" = {pickupId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (pickup is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<T>(new Error("pickup.not_found", "Pickup was not found."));
            }

            var outcome = await action(pickup, cancellationToken);
            if (outcome.IsFailure)
            {
                await tx.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return Result.Failure<T>(outcome.Error);
            }

            dbContext.PickupAuditRecords.Add(outcome.Value.Audit);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Result.Success(outcome.Value.Value);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<T>(new Error("pickup.concurrent_conflict", "Pickup was modified concurrently. Refresh and retry."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
        Guid pickupId,
        Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var pickup = await dbContext.Pickups
                .FromSqlInterpolated($"SELECT * FROM pickup.pickups WHERE \"Id\" = {pickupId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (pickup is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<T>(new Error("pickup.not_found", "Pickup was not found."));
            }

            var (outcome, audit) = await action(pickup, cancellationToken);
            if (audit is not null)
            {
                dbContext.PickupAuditRecords.Add(audit);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return outcome;
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<T>(new Error("pickup.concurrent_conflict", "Pickup was modified concurrently. Refresh and retry."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
