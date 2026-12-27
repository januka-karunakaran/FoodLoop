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
