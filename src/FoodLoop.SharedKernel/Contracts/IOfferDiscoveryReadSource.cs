namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Public/recipient-safe offer projection for geospatial discovery (masks precise street address and creator ID).
/// </summary>
public sealed record OfferDiscoveryCandidate(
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
    double? PickupLatitude,
    double? PickupLongitude,
    string? StorageCondition,
    string? AllergenInfo,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset? BestBeforeUtc,
    bool DonorSafetyAttestationConfirmed,
    double? DistanceMeters);

/// <summary>
/// Bounded geospatial and filter parameters for offer discovery.
/// </summary>
public sealed record OfferDiscoveryQuery(
    double? Latitude = null,
    double? Longitude = null,
    double? RadiusMeters = null,
    string? Category = null,
    string? Unit = null,
    decimal? MinAvailableQuantity = null,
    decimal? MaxAvailableQuantity = null,
    DateTimeOffset? PickupAfterUtc = null,
    DateTimeOffset? PickupBeforeUtc = null,
    string? StorageCondition = null);

/// <summary>
/// Cross-module read contract allowing Discovery to query discoverable offers without direct module coupling.
/// </summary>
public interface IOfferDiscoveryReadSource
{
    Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
        OfferDiscoveryQuery query,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<OfferDiscoveryCandidate?> GetPublicCandidateByIdAsync(
        Guid offerId,
        double? originLatitude,
        double? originLongitude,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
