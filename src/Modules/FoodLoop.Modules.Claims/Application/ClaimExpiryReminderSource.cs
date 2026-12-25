using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Queries active claims whose pickup deadline falls within the upcoming reminder window.
/// </summary>
public sealed class ClaimExpiryReminderSource(ClaimsDbContext dbContext) : IExpiryReminderSource
{
    public async Task<IReadOnlyList<PendingExpiryReminder>> GetExpiringReservationsAsync(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken)
        => await dbContext.Claims
            .AsNoTracking()
            .Where(c => (c.Status == ClaimStatus.Reserved || c.Status == ClaimStatus.Accepted)
                        && c.PickupDeadlineUtc > windowStartUtc
                        && c.PickupDeadlineUtc <= windowEndUtc)
            .Select(c => new PendingExpiryReminder(
                c.Id,
                c.OfferId,
                c.RecipientOrganizationId,
                c.PickupDeadlineUtc))
            .ToListAsync(cancellationToken);
}
