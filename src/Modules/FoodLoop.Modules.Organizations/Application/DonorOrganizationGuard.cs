using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Organizations.Application;

/// <summary>
/// Implements <see cref="IDonorOrganizationGuard"/> for the Offers module using Organizations module rules.
/// </summary>
public sealed class DonorOrganizationGuard(
    IOrganizationService organizationService,
    IOrganizationPermissionResolver permissionResolver,
    IOrganizationEligibilityService eligibilityService) : IDonorOrganizationGuard
{
    public async Task<DonorOfferAccessResult> CheckDraftAccessAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var orgResult = await organizationService.GetByIdAsync(
            donorOrganizationId,
            actorAccountId,
            isAdministrator: false,
            cancellationToken);

        if (orgResult.IsFailure)
        {
            return orgResult.Error.Code == "organizations.not_found"
                ? new DonorOfferAccessResult(DonorOfferAccessStatus.OrganizationNotFound, "Donor organization was not found.")
                : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, "You do not have permission to access this donor organization.");
        }

        if (orgResult.Value.Type != OrganizationType.Donor)
        {
            return new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, "Only donor organizations may manage food offers.");
        }

        var canPublish = await permissionResolver.HasPermissionAsync(
            donorOrganizationId,
            actorAccountId,
            OrganizationPermission.PublishOffers,
            cancellationToken);

        return canPublish
            ? new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)
            : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, "Only active organization owners or staff may manage food offers.");
    }

    public async Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var eligibility = await eligibilityService.CanPublishOffersAsync(
            donorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (eligibility.IsEligible)
        {
            return new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed);
        }

        return eligibility.FailureCode switch
        {
            "organizations.not_found" => new DonorOfferAccessResult(DonorOfferAccessStatus.OrganizationNotFound, eligibility.FailureReason),
            "organizations.suspended" or "organizations.not_verified" => new DonorOfferAccessResult(DonorOfferAccessStatus.NotVerifiedOrSuspended, eligibility.FailureReason),
            _ => new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden, eligibility.FailureReason)
        };
    }
}
