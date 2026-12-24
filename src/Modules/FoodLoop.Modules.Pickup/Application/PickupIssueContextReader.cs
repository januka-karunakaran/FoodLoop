using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Pickup.Application;

/// <summary>
/// Reads pickup organization linkage for handover issue reporting.
/// </summary>
public sealed class PickupIssueContextReader(PickupDbContext dbContext) : IPickupIssueContextReader
{
    public async Task<PickupIssueContext?> GetPickupContextAsync(
        Guid pickupId,
        CancellationToken cancellationToken)
    {
        var pickup = await dbContext.Pickups
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pickupId, cancellationToken);

        return pickup is null
            ? null
            : new PickupIssueContext(
                pickup.Id,
                pickup.ClaimId,
                pickup.OfferId,
                pickup.DonorOrganizationId,
                pickup.RecipientOrganizationId);
    }
}
