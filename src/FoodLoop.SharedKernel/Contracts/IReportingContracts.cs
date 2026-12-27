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
