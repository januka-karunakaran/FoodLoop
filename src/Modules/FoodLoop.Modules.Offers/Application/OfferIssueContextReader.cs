using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Reads offer visibility and donor organization linkage for moderation reporting.
/// </summary>
public sealed class OfferIssueContextReader(OffersDbContext dbContext) : IOfferIssueContextReader
{
    public async Task<OfferIssueContext?> GetOfferContextAsync(
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return null;
        }

        var isVisible = offer.Status is FoodOfferStatus.Published
            or FoodOfferStatus.PartiallyReserved;

        return new OfferIssueContext(offer.Id, offer.DonorOrganizationId, isVisible);
    }
}
