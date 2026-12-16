using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Safety.Application;

/// <summary>
/// Enforces mandatory donor-declared safety completeness, cold-chain storage compatibility, and best-before boundaries before publication.
/// FoodLoop records donor declarations and does not certify food safety.
/// </summary>
public sealed class OfferSafetyPolicy : IOfferSafetyPolicy
{
    public OfferSafetyPolicyResult EvaluateForPublish(OfferSafetyPolicyInput input, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.DonorSafetyAttestationConfirmed)
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.attestation_required",
                "Donor safety attestation must be confirmed before publishing an offer.");
        }

        if (string.IsNullOrWhiteSpace(input.StorageCondition))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.storage_condition_required",
                "Storage condition is required before publishing an offer.");
        }

        if (input.RequiresColdChainByDefault &&
            string.Equals(input.StorageCondition, "Ambient", StringComparison.OrdinalIgnoreCase))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.cold_chain_required",
                $"Category '{input.CategoryCode}' cannot be stored at Ambient temperature; specify Chilled, Frozen, or HotHeld.");
        }

        if (string.IsNullOrWhiteSpace(input.AllergenInfo))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.allergen_info_required",
                "Donor-declared allergen information is required before publishing an offer.");
        }

        if (!input.BestBeforeUtc.HasValue || input.BestBeforeUtc.Value <= utcNow)
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.best_before_expired",
                "Best-before timestamp must be in the future at the time of publication.");
        }

        if (input.PickupWindowEndUtc.HasValue && input.BestBeforeUtc.Value < input.PickupWindowEndUtc.Value)
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.best_before_before_pickup_end",
                "Best-before timestamp cannot be earlier than the pickup window end.");
        }

        return new OfferSafetyPolicyResult(true, null, null);
    }
}
