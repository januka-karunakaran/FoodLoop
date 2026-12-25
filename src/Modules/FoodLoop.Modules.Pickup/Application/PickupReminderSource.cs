using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Pickup.Application;

/// <summary>
/// Queries scheduled or collector-assigned pickups starting within the upcoming reminder window.
/// </summary>
public sealed class PickupReminderSource(PickupDbContext dbContext) : IPickupReminderSource
{
    public async Task<IReadOnlyList<PendingPickupReminder>> GetUpcomingPickupsAsync(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken)
        => await dbContext.Pickups
            .AsNoTracking()
            .Where(p => (p.Status == PickupStatus.Scheduled || p.Status == PickupStatus.CollectorAssigned)
                        && p.ScheduledStartUtc > windowStartUtc
                        && p.ScheduledStartUtc <= windowEndUtc)
            .Select(p => new PendingPickupReminder(
                p.Id,
                p.ClaimId,
                p.OfferId,
                p.RecipientOrganizationId,
                p.AssignedCollectorAccountId,
                p.ScheduledStartUtc))
            .ToListAsync(cancellationToken);
}
