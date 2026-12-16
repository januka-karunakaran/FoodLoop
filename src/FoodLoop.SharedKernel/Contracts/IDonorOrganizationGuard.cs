namespace FoodLoop.SharedKernel.Contracts;

public enum DonorOfferAccessStatus
{
    Allowed = 0,
    OrganizationNotFound = 1,
    Forbidden = 2,
    NotVerifiedOrSuspended = 3
}

public sealed record DonorOfferAccessResult(
    DonorOfferAccessStatus Status,
    string? FailureReason = null);

/// <summary>
/// Cross-module contract allowing the Offers module to verify donor organization ownership and eligibility without direct module coupling.
/// </summary>
public interface IDonorOrganizationGuard
{
    Task<DonorOfferAccessResult> CheckDraftAccessAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);
}
