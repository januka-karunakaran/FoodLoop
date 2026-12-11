using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

public sealed record OrganizationEligibilityResult(
    bool IsEligible,
    OrganizationType? OrganizationType,
    OrganizationVerificationStatus? VerificationStatus,
    string? FailureCode,
    string? FailureReason);

public interface IOrganizationEligibilityService
{
    Task<OrganizationEligibilityResult> CanPublishOffersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<OrganizationEligibilityResult> CanClaimOffersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Evaluates effective organization verification, suspension, type, and active membership eligibility for publish and claim policies.
/// </summary>
public sealed class OrganizationEligibilityService(
    OrganizationsDbContext dbContext) : IOrganizationEligibilityService
{
    public async Task<OrganizationEligibilityResult> CanPublishOffersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var org = await dbContext.Organizations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        var membership = await dbContext.Memberships
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.OrganizationId == organizationId && m.AccountId == actorAccountId,
                cancellationToken);

        return EvaluatePublishEligibility(org, membership);
    }

    public async Task<OrganizationEligibilityResult> CanClaimOffersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var org = await dbContext.Organizations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        var membership = await dbContext.Memberships
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.OrganizationId == organizationId && m.AccountId == actorAccountId,
                cancellationToken);

        return EvaluateClaimEligibility(org, membership);
    }

    public static OrganizationEligibilityResult EvaluatePublishEligibility(
        Organization? organization,
        OrganizationMembership? membership)
    {
        var baseCheck = EvaluateOrganizationStatus(organization, OrganizationType.Donor, "organizations.wrong_type_for_publish", "Only verified donor organizations can publish food offers.");
        if (baseCheck is not null)
        {
            return baseCheck;
        }

        if (membership is null || membership.Status != MembershipStatus.Active)
        {
            return new OrganizationEligibilityResult(
                false,
                organization!.Type,
                organization.VerificationStatus,
                "organizations.membership_inactive",
                "An active organization membership is required to publish food offers.");
        }

        if (membership.Role != OrganizationRole.Owner && membership.Role != OrganizationRole.Staff)
        {
            return new OrganizationEligibilityResult(
                false,
                organization!.Type,
                organization.VerificationStatus,
                "organizations.insufficient_role",
                "Only organization owners or staff may publish food offers.");
        }

        return new OrganizationEligibilityResult(
            true,
            organization!.Type,
            organization.VerificationStatus,
            null,
            null);
    }

    public static OrganizationEligibilityResult EvaluateClaimEligibility(
        Organization? organization,
        OrganizationMembership? membership)
    {
        var baseCheck = EvaluateOrganizationStatus(organization, OrganizationType.Recipient, "organizations.wrong_type_for_claim", "Only verified recipient organizations can claim food offers.");
        if (baseCheck is not null)
        {
            return baseCheck;
        }

        if (membership is null || membership.Status != MembershipStatus.Active)
        {
            return new OrganizationEligibilityResult(
                false,
                organization!.Type,
                organization.VerificationStatus,
                "organizations.membership_inactive",
                "An active organization membership is required to claim food offers.");
        }

        return new OrganizationEligibilityResult(
            true,
            organization!.Type,
            organization.VerificationStatus,
            null,
            null);
    }

    private static OrganizationEligibilityResult? EvaluateOrganizationStatus(
        Organization? organization,
        OrganizationType expectedType,
        string wrongTypeCode,
        string wrongTypeMessage)
    {
        if (organization is null)
        {
            return new OrganizationEligibilityResult(
                false,
                null,
                null,
                "organizations.not_found",
                "Organization was not found.");
        }

        if (organization.Type != expectedType)
        {
            return new OrganizationEligibilityResult(
                false,
                organization.Type,
                organization.VerificationStatus,
                wrongTypeCode,
                wrongTypeMessage);
        }

        if (organization.VerificationStatus == OrganizationVerificationStatus.Suspended)
        {
            return new OrganizationEligibilityResult(
                false,
                organization.Type,
                organization.VerificationStatus,
                "organizations.suspended",
                "Organization is suspended and cannot perform marketplace actions.");
        }

        if (!organization.IsEligibleForMarketplace)
        {
            return new OrganizationEligibilityResult(
                false,
                organization.Type,
                organization.VerificationStatus,
                "organizations.not_verified",
                $"Organization verification status '{organization.VerificationStatus}' is not eligible.");
        }

        return null;
    }
}
