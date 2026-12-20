using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Safety.Application;

/// <summary>
/// Adapts <see cref="ISafetyListingPolicyService"/> to the SharedKernel <see cref="IOfferListingRestrictionPolicy"/> contract.
/// </summary>
public sealed class SafetyListingRestrictionPolicy(
    ISafetyListingPolicyService policyService) : IOfferListingRestrictionPolicy
{
    public Task<OfferSafetyPolicyResult> EvaluateListingAsync(
        string categoryCode,
        string title,
        string description,
        CancellationToken cancellationToken) =>
        policyService.EvaluateListingRestrictionAsync(categoryCode, title, description, cancellationToken);
}
