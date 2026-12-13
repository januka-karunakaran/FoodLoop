using FoodLoop.Modules.Offers.Application;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Offers module endpoints onto the versioned API route group.
/// </summary>
public static class OffersEndpoints
{
    public static RouteGroupBuilder MapOffersEndpoints(this RouteGroupBuilder v1)
    {
        var offers = v1.MapGroup("/offers")
            .RequireAuthorization();

        offers.MapGet("/reference-data", async (
                IOfferReferenceDataService referenceDataService,
                CancellationToken cancellationToken) =>
            {
                var data = await referenceDataService.GetReferenceDataAsync(cancellationToken);
                return Results.Ok(data);
            })
            .AllowAnonymous();

        return v1;
    }
}
