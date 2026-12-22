using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FoodLoop.Modules.Discovery.Application;
using FoodLoop.SharedKernel;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Discovery module geospatial service-area and offer discovery endpoints onto the versioned API route group.
/// </summary>
public static class DiscoveryEndpoints
{
    public static RouteGroupBuilder MapDiscoveryEndpoints(this RouteGroupBuilder v1)
    {
        var discovery = v1.MapGroup("/discovery")
            .RequireAuthorization();

        discovery.MapPut("/service-areas/{organizationId:guid}", async (
                Guid organizationId,
                UpsertRecipientServiceAreaRequest request,
                ClaimsPrincipal user,
                IRecipientServiceAreaService serviceAreaService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await serviceAreaService.UpsertAsync(organizationId, accountId, request, cancellationToken);
                return result.IsFailure ? MapDiscoveryError(result.Error) : Results.Ok(result.Value);
            });

        discovery.MapGet("/service-areas/{organizationId:guid}", async (
                Guid organizationId,
                IRecipientServiceAreaService serviceAreaService,
                CancellationToken cancellationToken) =>
            {
                var result = await serviceAreaService.GetByOrganizationIdAsync(organizationId, cancellationToken);
                return result.IsFailure ? MapDiscoveryError(result.Error) : Results.Ok(result.Value);
            });

        discovery.MapGet("/offers", async (
                Guid recipientOrganizationId,
                double? latitude,
                double? longitude,
                double? radiusMeters,
                string? category,
                string? unit,
                decimal? minAvailableQuantity,
                decimal? maxAvailableQuantity,
                string? excludeAllergen,
                bool? includeUnknownAllergenDisclosures,
                DateTimeOffset? pickupAfterUtc,
                DateTimeOffset? pickupBeforeUtc,
                string? storageCondition,
                DiscoverySortBy? sortBy,
                int? page,
                int? pageSize,
                decimal? recipientCapacityUnits,
                ClaimsPrincipal user,
                IOfferDiscoveryService discoveryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await discoveryService.DiscoverAsync(
                    new DiscoverOffersRequest(
                        recipientOrganizationId,
                        latitude,
                        longitude,
                        radiusMeters,
                        category,
                        unit,
                        minAvailableQuantity,
                        maxAvailableQuantity,
                        excludeAllergen,
                        includeUnknownAllergenDisclosures ?? false,
                        pickupAfterUtc,
                        pickupBeforeUtc,
                        storageCondition,
                        sortBy ?? DiscoverySortBy.ExpiryAsc,
                        page ?? 1,
                        pageSize ?? 20,
                        recipientCapacityUnits),
                    accountId,
                    cancellationToken);
                return result.IsFailure ? MapDiscoveryError(result.Error) : Results.Ok(result.Value);
            });

        discovery.MapGet("/offers/{offerId:guid}", async (
                Guid offerId,
                double? originLatitude,
                double? originLongitude,
                IOfferDiscoveryService discoveryService,
                CancellationToken cancellationToken) =>
            {
                var result = await discoveryService.GetPublicDetailAsync(
                    offerId,
                    originLatitude,
                    originLongitude,
                    cancellationToken);
                return result.IsFailure ? MapDiscoveryError(result.Error) : Results.Ok(result.Value);
            })
            .AllowAnonymous();

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapDiscoveryError(Error error)
    {
        var statusCode = error.Code switch
        {
            "discovery.service_area_not_found" or "discovery.organization_not_found" or "discovery.offer_not_found" => StatusCodes.Status404NotFound,
            "discovery.forbidden" or "discovery.recipient_not_verified_or_suspended" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
