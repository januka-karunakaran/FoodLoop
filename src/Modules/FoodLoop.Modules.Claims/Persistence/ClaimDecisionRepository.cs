using FoodLoop.Modules.Claims.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Persistence;

public interface IClaimDecisionRepository
{
    Task<Result<T>> ExecuteDecisionAsync<T>(
        Guid claimId,
        Func<Claim, InventoryReservation, CancellationToken, Task<Result<(T Value, ClaimAuditRecord Audit, ClaimOutboxEvent Outbox, Func<Task<Result>>? AfterSave)>>> action,
        CancellationToken cancellationToken);
}

/// <summary>
/// Transaction-safe repository for claim approval, rejection, cancellation, and expiry state transitions.
/// </summary>
public sealed class ClaimDecisionRepository(ClaimsDbContext dbContext) : IClaimDecisionRepository
{
    public async Task<Result<T>> ExecuteDecisionAsync<T>(
        Guid claimId,
        Func<Claim, InventoryReservation, CancellationToken, Task<Result<(T Value, ClaimAuditRecord Audit, ClaimOutboxEvent Outbox, Func<Task<Result>>? AfterSave)>>> action,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var claim = await dbContext.Claims
                .FromSqlInterpolated($"SELECT * FROM claims.claims WHERE \"Id\" = {claimId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (claim is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<T>(new Error("claims.not_found", "Claim was not found."));
            }

            var reservation = await dbContext.InventoryReservations
                .FirstOrDefaultAsync(r => r.ClaimId == claimId, cancellationToken);
            if (reservation is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure<T>(new Error("claims.reservation_not_found", "Inventory reservation for claim was not found."));
            }

            var outcome = await action(claim, reservation, cancellationToken);
            if (outcome.IsFailure)
            {
                await tx.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                return Result.Failure<T>(outcome.Error);
            }

            var (value, audit, outbox, afterSave) = outcome.Value;
            dbContext.ClaimAuditRecords.Add(audit);
            dbContext.ClaimOutboxEvents.Add(outbox);
            await dbContext.SaveChangesAsync(cancellationToken);

            if (afterSave is not null)
            {
                var afterResult = await afterSave();
                if (afterResult.IsFailure)
                {
                    await tx.RollbackAsync(cancellationToken);
                    dbContext.ChangeTracker.Clear();
                    return Result.Failure<T>(afterResult.Error);
                }
            }

            await tx.CommitAsync(cancellationToken);
            return Result.Success(value);
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure<T>(new Error(
                "claims.concurrent_conflict",
                "Claim was modified concurrently. Refresh and retry."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
