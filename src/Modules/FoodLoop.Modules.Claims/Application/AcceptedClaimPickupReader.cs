using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Reads claim acceptance status and quantities for Pickup module initialization.
/// </summary>
public sealed class AcceptedClaimPickupReader(ClaimsDbContext dbContext) : IAcceptedClaimPickupReader
{
    public async Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(
        Guid claimId,
        CancellationToken cancellationToken)
    {
        var claim = await dbContext.Claims
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == claimId, cancellationToken);

        if (claim is null)
        {
            return null;
        }

        return new AcceptedClaimForPickup(
            claim.Id,
            claim.OfferId,
            claim.DonorOrganizationId,
            claim.RecipientOrganizationId,
            claim.ClaimedQuantity,
            claim.UnitCode,
            claim.PickupDeadlineUtc,
            claim.Status == ClaimStatus.Accepted,
            claim.Status.ToString());
    }
}
