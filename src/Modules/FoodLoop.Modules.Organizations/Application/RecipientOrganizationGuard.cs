using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Organizations.Application;

/// <summary>
/// Implements <see cref="IRecipientOrganizationGuard"/> for the Discovery module using Organizations eligibility rules.
/// </summary>
public sealed class RecipientOrganizationGuard(
    IOrganizationEligibilityService eligibilityService) : IRecipientOrganizationGuard
{
    public async Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var eligibility = await eligibilityService.CanClaimOffersAsync(
            recipientOrganizationId,
            actorAccountId,
            cancellationToken);

        if (eligibility.IsEligible)
        {
            return new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed);
        }

        return eligibility.FailureCode switch
        {
            "organizations.not_found" => new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.OrganizationNotFound, eligibility.FailureReason),
            "organizations.forbidden" or "organizations.wrong_type" => new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden, eligibility.FailureReason),
            _ => new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended, eligibility.FailureReason)
        };
    }
}
