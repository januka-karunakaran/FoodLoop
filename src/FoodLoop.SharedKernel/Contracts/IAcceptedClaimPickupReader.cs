namespace FoodLoop.SharedKernel.Contracts;

public sealed record AcceptedClaimForPickup(
    Guid ClaimId,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid RecipientOrganizationId,
    decimal ClaimedQuantity,
    string UnitCode,
    DateTimeOffset PickupDeadlineUtc,
    bool IsAccepted,
    string CurrentStatus);

/// <summary>
/// Cross-module contract allowing Pickup to verify that a claim is in Accepted status before initializing collection.
/// </summary>
public interface IAcceptedClaimPickupReader
{
    Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(
        Guid claimId,
        CancellationToken cancellationToken);
}
