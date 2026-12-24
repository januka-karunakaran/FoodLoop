using FoodLoop.Modules.Claims.Domain;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodLoop.Modules.Claims.Persistence;

public interface IClaimReservationRepository
{
    Task<Claim?> FindByIdempotencyKeyAsync(
        Guid recipientOrganizationId,
        string idempotencyKey,
        CancellationToken cancellationToken);

    Task<Result> SaveNewClaimAtomicAsync(
        Claim claim,
        InventoryReservation reservation,
        ClaimAuditRecord auditRecord,
        ClaimOutboxEvent outboxEvent,
        Func<Task<Result>>? postInsertCheck,
        CancellationToken cancellationToken);
}

/// <summary>
/// Transaction-safe repository for persisting claims, reservations, and append-only audit records atomically.
/// </summary>
public sealed class ClaimReservationRepository(ClaimsDbContext dbContext) : IClaimReservationRepository
{
    public Task<Claim?> FindByIdempotencyKeyAsync(
        Guid recipientOrganizationId,
        string idempotencyKey,
        CancellationToken cancellationToken)
        => dbContext.Claims
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.RecipientOrganizationId == recipientOrganizationId && c.IdempotencyKey == idempotencyKey,
                cancellationToken);

    public async Task<Result> SaveNewClaimAtomicAsync(
        Claim claim,
        InventoryReservation reservation,
        ClaimAuditRecord auditRecord,
        ClaimOutboxEvent outboxEvent,
        Func<Task<Result>>? postInsertCheck,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Claims.Add(claim);
            dbContext.InventoryReservations.Add(reservation);
            dbContext.ClaimAuditRecords.Add(auditRecord);
            dbContext.ClaimOutboxEvents.Add(outboxEvent);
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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == "23505")
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Result.Failure(new Error("claims.duplicate_idempotency_key", "A claim with this idempotency key already exists."));
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
