using FoodLoop.Modules.Discovery.Domain;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Discovery.Application;

public sealed record DiscoverOffersRequest(
    Guid RecipientOrganizationId,
    double? Latitude = null,
    double? Longitude = null,
    double? RadiusMeters = null,
    string? Category = null,
    string? Unit = null,
    decimal? MinAvailableQuantity = null,
    decimal? MaxAvailableQuantity = null,
    string? ExcludeAllergen = null,
    bool IncludeUnknownAllergenDisclosures = false,
    DateTimeOffset? PickupAfterUtc = null,
    DateTimeOffset? PickupBeforeUtc = null,
    string? StorageCondition = null,
    DiscoverySortBy SortBy = DiscoverySortBy.ExpiryAsc,
    int Page = 1,
    int PageSize = 20,
    decimal? RecipientCapacityUnits = null);

public sealed record DiscoverOffersResponse(
    Guid RecipientOrganizationId,
    IReadOnlyList<OfferDiscoveryCandidate> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage,
    DiscoverySortBy SortBy,
    DateTimeOffset EvaluatedAtUtc);

public sealed record PublicOfferDetailProjection(
    Guid OfferId,
    Guid DonorOrganizationId,
    string Title,
    string Description,
    string CategoryCode,
    string UnitCode,
    string Status,
    decimal AvailableQuantity,
    DateTimeOffset? PickupWindowStartUtc,
    DateTimeOffset? PickupWindowEndUtc,
    DateTimeOffset? ExpiresAtUtc,
    string? PickupCity,
    string? PickupDistrict,
    double? ApproximateLatitude,
    double? ApproximateLongitude,
    double? ApproximateDistanceMeters,
    string? StorageCondition,
    string? DonorAllergenDeclaration,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset? BestBeforeUtc,
    bool DonorSafetyAttestationConfirmed,
    bool PlatformCertifiesFoodSafety,
    string NonCertificationNotice,
    bool PrivateAddressAndContactMasked);

public interface IOfferDiscoveryService
{
    Task<Result<DiscoverOffersResponse>> DiscoverAsync(
        DiscoverOffersRequest request,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<PublicOfferDetailProjection>> GetPublicDetailAsync(
        Guid offerId,
        double? originLatitude,
        double? originLongitude,
        CancellationToken cancellationToken);
}

/// <summary>
/// Coordinates verified recipient authorization, bounded geospatial query validation, and offer visibility filtering.
/// </summary>
public sealed class OfferDiscoveryService(
    IRecipientOrganizationGuard recipientGuard,
    IOfferDiscoveryReadSource offerReadSource,
    DiscoveryDbContext discoveryDbContext,
    TimeProvider timeProvider) : IOfferDiscoveryService
{
    public const double DefaultServiceAreaRadiusMeters = 25_000d;
    public const int MaxPageSize = 100;

    public async Task<Result<DiscoverOffersResponse>> DiscoverAsync(
        DiscoverOffersRequest request,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Page < 1 || request.PageSize < 1 || request.PageSize > MaxPageSize)
        {
            return Result.Failure<DiscoverOffersResponse>(new Error(
                "discovery.invalid_pagination",
                $"Page must be >= 1 and PageSize must be between 1 and {MaxPageSize}."));
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(
            request.RecipientOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            var error = access.Status switch
            {
                RecipientDiscoveryAccessStatus.OrganizationNotFound => new Error("discovery.organization_not_found", access.FailureReason ?? "Recipient organization was not found."),
                RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended => new Error("discovery.recipient_not_verified_or_suspended", access.FailureReason ?? "Recipient organization must be verified and active to discover offers."),
                _ => new Error("discovery.forbidden", access.FailureReason ?? "You do not have permission to discover offers for this organization.")
            };

            return Result.Failure<DiscoverOffersResponse>(error);
        }

        var queryResult = await BuildValidatedQueryAsync(request, cancellationToken);
        if (queryResult.IsFailure)
        {
            return Result.Failure<DiscoverOffersResponse>(queryResult.Error);
        }

        var now = timeProvider.GetUtcNow();
        var candidates = await offerReadSource.QueryDiscoverableCandidatesAsync(queryResult.Value, now, cancellationToken);
        var filtered = candidates
            .Where(c => OfferVisibilityPolicy.IsVisible(c, now))
            .Where(c => OfferDietaryAndTimeFilter.Matches(
                c,
                request.ExcludeAllergen,
                request.IncludeUnknownAllergenDisclosures,
                request.PickupAfterUtc,
                request.PickupBeforeUtc));

        var sorted = request.SortBy == DiscoverySortBy.BestMatch
            ? OfferDiscoveryRanker.Rank(
                filtered,
                now,
                queryResult.Value.RadiusMeters ?? DefaultServiceAreaRadiusMeters,
                request.RecipientCapacityUnits)
            : OfferDiscoverySorter.Sort(filtered, request.SortBy);
        var totalCount = sorted.Count;
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)request.PageSize);
        var pageItems = sorted
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToList();

        return Result.Success(new DiscoverOffersResponse(
            request.RecipientOrganizationId,
            pageItems,
            totalCount,
            request.Page,
            request.PageSize,
            totalPages,
            request.Page > 1,
            request.Page < totalPages,
            request.SortBy,
            now));
    }

    public async Task<Result<PublicOfferDetailProjection>> GetPublicDetailAsync(
        Guid offerId,
        double? originLatitude,
        double? originLongitude,
        CancellationToken cancellationToken)
    {
        if (originLatitude.HasValue != originLongitude.HasValue)
        {
            return Result.Failure<PublicOfferDetailProjection>(
                new Error("discovery.incomplete_coordinates", "Both originLatitude and originLongitude must be provided together."));
        }

        if (originLatitude.HasValue)
        {
            var coordCheck = RecipientServiceArea.ValidateCoordinate(originLatitude.Value, originLongitude!.Value);
            if (coordCheck.IsFailure)
            {
                return Result.Failure<PublicOfferDetailProjection>(coordCheck.Error);
            }
        }

        var now = timeProvider.GetUtcNow();
        var candidate = await offerReadSource.GetPublicCandidateByIdAsync(
            offerId,
            originLatitude,
            originLongitude,
            now,
            cancellationToken);

        if (candidate is null || !OfferVisibilityPolicy.IsVisible(candidate, now))
        {
            return Result.Failure<PublicOfferDetailProjection>(
                new Error("discovery.offer_not_found", $"Offer '{offerId}' was not found or is not publicly discoverable."));
        }

        return Result.Success(new PublicOfferDetailProjection(
            candidate.OfferId,
            candidate.DonorOrganizationId,
            candidate.Title,
            candidate.Description,
            candidate.CategoryCode,
            candidate.UnitCode,
            candidate.Status,
            candidate.AvailableQuantity,
            candidate.PickupWindowStartUtc,
            candidate.PickupWindowEndUtc,
            candidate.ExpiresAtUtc,
            candidate.PickupCity,
            candidate.PickupDistrict,
            candidate.PickupLatitude.HasValue ? Math.Round(candidate.PickupLatitude.Value, 2, MidpointRounding.AwayFromZero) : null,
            candidate.PickupLongitude.HasValue ? Math.Round(candidate.PickupLongitude.Value, 2, MidpointRounding.AwayFromZero) : null,
            candidate.DistanceMeters,
            candidate.StorageCondition,
            candidate.AllergenInfo,
            candidate.PreparedAtUtc,
            candidate.BestBeforeUtc,
            candidate.DonorSafetyAttestationConfirmed,
            PlatformCertifiesFoodSafety: false,
            NonCertificationNotice: "Food safety, allergen, and storage details are self-declared by the donor organization. FoodLoop does not inspect, test, or certify food safety or allergen absence.",
            PrivateAddressAndContactMasked: true));
    }

    private async Task<Result<OfferDiscoveryQuery>> BuildValidatedQueryAsync(
        DiscoverOffersRequest request,
        CancellationToken cancellationToken)
    {
        var hasLat = request.Latitude.HasValue;
        var hasLon = request.Longitude.HasValue;
        if (hasLat != hasLon)
        {
            return Result.Failure<OfferDiscoveryQuery>(
                new Error("discovery.incomplete_coordinates", "Both latitude and longitude must be provided together."));
        }

        double? lat = request.Latitude;
        double? lon = request.Longitude;
        double? radius = request.RadiusMeters;

        if (hasLat && hasLon)
        {
            var coordCheck = RecipientServiceArea.ValidateCoordinate(lat!.Value, lon!.Value);
            if (coordCheck.IsFailure)
            {
                return Result.Failure<OfferDiscoveryQuery>(coordCheck.Error);
            }
        }

        if (radius.HasValue)
        {
            if (!double.IsFinite(radius.Value)
                || radius.Value < RecipientServiceArea.MinRadiusMeters
                || radius.Value > RecipientServiceArea.MaxRadiusMeters)
            {
                return Result.Failure<OfferDiscoveryQuery>(new Error(
                    "discovery.invalid_radius",
                    $"Radius must be between {RecipientServiceArea.MinRadiusMeters} and {RecipientServiceArea.MaxRadiusMeters} meters."));
            }

            if (!hasLat)
            {
                var savedArea = await discoveryDbContext.RecipientServiceAreas
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.RecipientOrganizationId == request.RecipientOrganizationId, cancellationToken);

                if (savedArea is null)
                {
                    return Result.Failure<OfferDiscoveryQuery>(new Error(
                        "discovery.coordinates_required_for_radius",
                        "Latitude and longitude are required when filtering by radius without a saved service area."));
                }

                lat = savedArea.CenterLatitude;
                lon = savedArea.CenterLongitude;
            }
        }
        else if (!hasLat)
        {
            var savedArea = await discoveryDbContext.RecipientServiceAreas
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.RecipientOrganizationId == request.RecipientOrganizationId, cancellationToken);

            if (savedArea is not null)
            {
                lat = savedArea.CenterLatitude;
                lon = savedArea.CenterLongitude;
                radius = savedArea.RadiusMeters ?? DefaultServiceAreaRadiusMeters;
            }
        }

        if ((request.MinAvailableQuantity.HasValue || request.MaxAvailableQuantity.HasValue)
            && string.IsNullOrWhiteSpace(request.Unit))
        {
            return Result.Failure<OfferDiscoveryQuery>(new Error(
                "discovery.unit_required_for_quantity_filter",
                "An explicit measurement unit is required when filtering by quantity."));
        }

        if (request.MinAvailableQuantity.HasValue && request.MinAvailableQuantity.Value <= 0m)
        {
            return Result.Failure<OfferDiscoveryQuery>(new Error(
                "discovery.invalid_quantity_range",
                "Minimum available quantity must be greater than zero."));
        }

        if (request.MaxAvailableQuantity.HasValue && request.MaxAvailableQuantity.Value <= 0m)
        {
            return Result.Failure<OfferDiscoveryQuery>(new Error(
                "discovery.invalid_quantity_range",
                "Maximum available quantity must be greater than zero."));
        }

        if (request.MinAvailableQuantity.HasValue
            && request.MaxAvailableQuantity.HasValue
            && request.MinAvailableQuantity.Value > request.MaxAvailableQuantity.Value)
        {
            return Result.Failure<OfferDiscoveryQuery>(new Error(
                "discovery.invalid_quantity_range",
                "Minimum available quantity cannot exceed maximum available quantity."));
        }

        if (request.PickupAfterUtc.HasValue
            && request.PickupBeforeUtc.HasValue
            && request.PickupAfterUtc.Value > request.PickupBeforeUtc.Value)
        {
            return Result.Failure<OfferDiscoveryQuery>(new Error(
                "discovery.invalid_pickup_time_range",
                "PickupAfterUtc cannot be later than PickupBeforeUtc."));
        }

        return Result.Success(new OfferDiscoveryQuery(
            lat,
            lon,
            radius,
            string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
            string.IsNullOrWhiteSpace(request.Unit) ? null : request.Unit.Trim(),
            request.MinAvailableQuantity,
            request.MaxAvailableQuantity,
            request.PickupAfterUtc,
            request.PickupBeforeUtc,
            string.IsNullOrWhiteSpace(request.StorageCondition) ? null : request.StorageCondition.Trim()));
    }
}
