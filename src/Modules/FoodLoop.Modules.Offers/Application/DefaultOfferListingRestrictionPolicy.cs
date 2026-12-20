using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Fallback listing restriction policy when Safety DB policy is not overridden.
/// </summary>
public sealed class DefaultOfferListingRestrictionPolicy : IOfferListingRestrictionPolicy
{
    public Task<OfferSafetyPolicyResult> EvaluateListingAsync(
        string categoryCode,
        string title,
        string description,
        CancellationToken cancellationToken) =>
        Task.FromResult(new OfferSafetyPolicyResult(true, null, null));
}
