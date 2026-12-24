namespace FoodLoop.SharedKernel.Contracts;

public sealed record PickupIssueContext(
    Guid PickupId,
    Guid ClaimId,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid RecipientOrganizationId);

/// <summary>
/// Cross-module contract allowing Moderation to resolve pickup linkage and involved organizations.
/// </summary>
public interface IPickupIssueContextReader
{
    Task<PickupIssueContext?> GetPickupContextAsync(
        Guid pickupId,
        CancellationToken cancellationToken);
}
