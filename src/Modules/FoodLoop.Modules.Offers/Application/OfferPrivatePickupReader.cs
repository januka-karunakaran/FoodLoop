using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Reads private offer pickup location details for authorized claim workflows.
/// </summary>
public sealed class OfferPrivatePickupReader(OffersDbContext dbContext) : IOfferPrivatePickupReader
{
    public async Task<OfferPrivatePickupDetails?> GetPrivatePickupDetailsAsync(
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null || !offer.HasValidPickupLocationAndWindow)
        {
            return null;
        }

        return new OfferPrivatePickupDetails(
            offer.Id,
            offer.PickupAddress!,
            offer.PickupCity!,
            offer.PickupDistrict!,
            offer.PickupLatitude!.Value,
            offer.PickupLongitude!.Value,
            offer.PickupWindowStartUtc!.Value,
            offer.PickupWindowEndUtc!.Value,
            offer.HandlingNotes);
    }
}
