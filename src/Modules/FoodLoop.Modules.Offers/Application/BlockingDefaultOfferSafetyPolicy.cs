using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Fail-closed default safety policy that blocks offer publication until the Safety module policy is wired.
/// </summary>
public sealed class BlockingDefaultOfferSafetyPolicy : IOfferSafetyPolicy
{
    public OfferSafetyPolicyResult EvaluateForPublish(OfferSafetyPolicyInput input, DateTimeOffset utcNow) =>
        new(
            false,
            "offers.safety_policy_unwired",
            "Offer publication is blocked until the mandatory food safety policy is configured.");
}
