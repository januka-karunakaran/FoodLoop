using FoodLoop.Modules.Claims.Domain;
using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Persistence;

public interface IClaimReservationRepository
{
    Task<Result> SaveNewClaimAtomicAsync(
        Claim claim,
        InventoryReservation reservation,
        ClaimAuditRecord auditRecord,
        Func<Task<Result>>? postInsertCheck,
        CancellationToken cancellationToken);
}

/// <summary>
/// Transaction-safe repository for persisting claims, reservations, and append-only audit records atomically.
/// </summary>
public sealed class ClaimReservationRepository(ClaimsDbContext dbContext) : IClaimReservationRepository
{
    public async Task<Result> SaveNewClaimAtomicAsync(
        Claim claim,
        InventoryReservation reservation,
        ClaimAuditRecord auditRecord,
        Func<Task<Result>>? postInsertCheck,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Claims.Add(claim);
            dbContext.InventoryReservations.Add(reservation);
            dbContext.ClaimAuditRecords.Add(auditRecord);
            await dbContext.SaveChangesAsync(cancellationToken);

            if (postInsertCheck is not null)
            {
                var check = await postInsertCheck();
                if (check.IsFailure)
                {
                    await tx.RollbackAsync(cancellationToken);
                    dbContext.ChangeTracker.Clear();
                    return check;
                }
            }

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
