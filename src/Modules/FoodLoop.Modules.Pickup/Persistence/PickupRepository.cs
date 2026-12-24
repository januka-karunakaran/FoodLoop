using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodLoop.Modules.Pickup.Persistence;

public interface IPickupRepository
{
    Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken);

    Task<Result> CreateAsync(PickupCollection pickup, PickupAuditRecord auditRecord, CancellationToken cancellationToken);
}

/// <summary>
/// EF Core repository for persisting Pickup aggregates and append-only audit records.
/// </summary>
public sealed class PickupRepository(PickupDbContext dbContext) : IPickupRepository
{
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
}
