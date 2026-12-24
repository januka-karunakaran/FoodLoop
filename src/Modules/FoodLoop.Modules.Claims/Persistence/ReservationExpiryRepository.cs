using FoodLoop.Modules.Claims.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Persistence;

public interface IReservationExpiryRepository
{
    Task<IReadOnlyList<Guid>> FindExpiredClaimIdsAsync(
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken cancellationToken);
}

/// <summary>
/// Queries active claims whose hold or pickup deadline has elapsed.
/// </summary>
public sealed class ReservationExpiryRepository(ClaimsDbContext dbContext) : IReservationExpiryRepository
{
    public async Task<IReadOnlyList<Guid>> FindExpiredClaimIdsAsync(
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken cancellationToken)
        => await dbContext.Claims
            .AsNoTracking()
            .Where(c => (c.Status == ClaimStatus.Reserved || c.Status == ClaimStatus.Accepted)
                && (c.HoldExpiresAtUtc <= utcNow || c.PickupDeadlineUtc <= utcNow))
            .OrderBy(c => c.HoldExpiresAtUtc)
            .Take(batchSize)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
}
