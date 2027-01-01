namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Read-only projection of a claim/donation history entry for donor and recipient reporting.
/// </summary>
public sealed record DonationHistoryItemDto(
    Guid ClaimId,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid RecipientOrganizationId,
    string Status,
    decimal ClaimedQuantity,
    string UnitCode,
    DateTimeOffset PickupDeadlineUtc,
    DateTimeOffset? CollectedAtUtc,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Paged response for organization-scoped donation history queries.
/// </summary>
public sealed record PagedDonationHistoryResponse(
    IReadOnlyList<DonationHistoryItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// Cross-module read contract allowing Reporting to query donation history without direct Claims module coupling.
/// </summary>
public interface IDonationHistoryReadSource
{
    Task<PagedDonationHistoryResponse> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<PagedDonationHistoryResponse> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

/// <summary>
/// Non-double-counted quantity breakdown for a single measurement unit.
/// </summary>
public sealed record UnitQuantityMetricsDto(
    string Unit,
    decimal OfferedQuantity,
    decimal AvailableQuantity,
    decimal ReservedQuantity,
    decimal CollectedQuantity,
    decimal ExpiredQuantity,
    decimal CancelledQuantity);

/// <summary>
/// Scoped quantity metrics response grouped by measurement unit.
/// </summary>
public sealed record QuantityMetricsResponse(
    Guid? OrganizationId,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    IReadOnlyList<UnitQuantityMetricsDto> ByUnit);

/// <summary>
/// Cross-module read contract allowing Reporting to aggregate offer quantities by unit without double counting.
/// </summary>
public interface IQuantityMetricsReadSource
{
    Task<IReadOnlyList<UnitQuantityMetricsDto>> GetQuantityMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Offer-side counts for impact summary reporting.
/// </summary>
public sealed record OfferImpactCountsDto(
    int TotalOffersPublished,
    int CompletedOffers);

/// <summary>
/// Claim-side counts for impact summary reporting.
/// </summary>
public sealed record ClaimImpactCountsDto(
    int TotalClaimsCreated,
    int CollectedClaims,
    int CancelledClaims,
    int ExpiredClaims);

/// <summary>
/// Combined impact summary counts across offers and claims.
/// </summary>
public sealed record ImpactSummaryCountsDto(
    int TotalOffersPublished,
    int CompletedOffers,
    int TotalClaimsCreated,
    int CollectedClaims,
    int CancelledClaims,
    int ExpiredClaims);

/// <summary>
/// Scoped impact summary response with UTC boundary metadata and unit-grouped quantities.
/// </summary>
public sealed record ImpactSummaryResponse(
    Guid? OrganizationId,
    string Scope,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    ImpactSummaryCountsDto Counts,
    IReadOnlyList<UnitQuantityMetricsDto> QuantitiesByUnit);

/// <summary>
/// Cross-module read contract for offer-side impact counts.
/// </summary>
public interface IOfferImpactReadSource
{
    Task<OfferImpactCountsDto> GetOfferImpactCountsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetPublishedOfferTimestampsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Cross-module read contract for claim-side impact counts and recipient unit quantities.
/// </summary>
public interface IClaimImpactReadSource
{
    Task<ClaimImpactCountsDto> GetClaimImpactCountsAsync(
        Guid? donorOrganizationId,
        Guid? recipientOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<UnitQuantityMetricsDto>> GetRecipientQuantityMetricsAsync(
        Guid recipientOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<CollectionDeadlineMetricsDto> GetCollectionDeadlineMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetFirstClaimTimestampsByOfferAsync(
        IReadOnlyCollection<Guid> offerIds,
        CancellationToken cancellationToken);

    Task<CancellationAndNoShowMetricsDto> GetCancellationAndNoShowMetricsAsync(
        Guid? donorOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Cross-module read contract for safety and handover issue resolution metrics.
/// </summary>
public interface IModerationMetricsReadSource
{
    Task<SafetyReportResolutionMetricsDto> GetSafetyReportResolutionMetricsAsync(
        Guid? targetOrganizationId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken cancellationToken);
}

/// <summary>
/// Cancellation and no-show metrics with explicitly documented denominators.
/// </summary>
public sealed record CancellationAndNoShowMetricsDto(
    int TotalClaims,
    int CancelledByDonorCount,
    int CancelledByRecipientCount,
    int RejectedCount,
    int ExpiredNoShowCount,
    decimal? CancellationRate,
    decimal? NoShowRate,
    string CancellationDenominator,
    string NoShowDenominator);

/// <summary>
/// Safety/handover issue report resolution metrics with explicitly documented denominator.
/// </summary>
public sealed record SafetyReportResolutionMetricsDto(
    int TotalIssuesReported,
    int ResolvedIssuesCount,
    int OpenOrInProgressIssuesCount,
    decimal? ResolutionRate,
    double? AverageResolutionHours,
    string ResolutionDenominator);

/// <summary>
/// Scoped reliability and safety resolution metrics response.
/// </summary>
public sealed record ReliabilityMetricsResponse(
    Guid? OrganizationId,
    string Scope,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    CancellationAndNoShowMetricsDto CancellationAndNoShow,
    SafetyReportResolutionMetricsDto SafetyReportResolution);

/// <summary>
/// Collection-before-deadline metrics with null rate when no collected claims exist.
/// </summary>
public sealed record CollectionDeadlineMetricsDto(
    int CollectedCount,
    int CollectedOnTimeCount,
    int CollectedLateCount,
    decimal? CollectionBeforeDeadlineRate);

/// <summary>
/// Time-to-first-claim distribution metrics in seconds across published offers.
/// </summary>
public sealed record TimeToFirstClaimMetricsDto(
    int PublishedOfferCount,
    int OffersWithClaimsCount,
    int OffersWithoutClaimsCount,
    double? AverageSeconds,
    double? MedianSeconds,
    double? MinSeconds,
    double? MaxSeconds);

/// <summary>
/// Scoped timeliness metrics response.
/// </summary>
public sealed record TimelinessMetricsResponse(
    Guid? OrganizationId,
    string Scope,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    CollectionDeadlineMetricsDto CollectionBeforeDeadline,
    TimeToFirstClaimMetricsDto TimeToFirstClaim);

/// <summary>
/// Unit-scoped impact estimate derived strictly from configured conversion methodology.
/// </summary>
public sealed record ImpactEstimateItemDto(
    string Unit,
    decimal CollectedQuantity,
    bool IsEstimateAvailable,
    decimal? EstimatedMeals,
    decimal? EstimatedCo2Kg,
    string EstimateLabel,
    string? MethodologyName,
    string? MethodologyVersion,
    string? SourceReference);

/// <summary>
/// Impact estimate response with explicit methodology disclosure and non-measured disclaimer.
/// </summary>
public sealed record ImpactEstimatesResponse(
    Guid? OrganizationId,
    string Scope,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    bool IsMethodologyConfigured,
    string? MethodologyName,
    string? MethodologyVersion,
    string EstimateDisclaimer,
    IReadOnlyList<ImpactEstimateItemDto> EstimatesByUnit);
