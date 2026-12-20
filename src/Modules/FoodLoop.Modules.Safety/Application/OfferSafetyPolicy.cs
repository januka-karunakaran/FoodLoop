using FoodLoop.Modules.Safety.Options;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Safety.Application;

/// <summary>
/// Enforces configurable donor-declared safety completeness, cold-chain storage compatibility,
/// preparation age limits, and best-before boundaries before publication.
/// FoodLoop records donor declarations and does not certify food safety.
/// </summary>
public sealed class OfferSafetyPolicy(IOptions<SafetyValidationOptions> options) : IOfferSafetyPolicy
{
    public OfferSafetyPolicy()
        : this(Microsoft.Extensions.Options.Options.Create(new SafetyValidationOptions()))
    {
    }

    public OfferSafetyPolicyResult EvaluateForPublish(OfferSafetyPolicyInput input, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rules = options.Value;

        if (rules.RequireDonorSafetyAttestation && !input.DonorSafetyAttestationConfirmed)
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

        if (rules.EnforceColdChainStorageForPerishables &&
            input.RequiresColdChainByDefault &&
            string.Equals(input.StorageCondition, "Ambient", StringComparison.OrdinalIgnoreCase))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.cold_chain_required",
                $"Category '{input.CategoryCode}' cannot be stored at Ambient temperature; specify Chilled, Frozen, or HotHeld.");
        }

        if (rules.RequireAllergenInfo && string.IsNullOrWhiteSpace(input.AllergenInfo))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.allergen_info_required",
                "Donor-declared allergen information is required before publishing an offer.");
        }

        if (rules.RequireHandlingNotesForColdChain &&
            input.RequiresColdChainByDefault &&
            string.IsNullOrWhiteSpace(input.HandlingNotes))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.handling_notes_required",
                "Donor handling instructions are required for cold-chain or hot-held food categories.");
        }

        var isPreparedMeals = string.Equals(input.CategoryCode, "PREPARED_MEALS", StringComparison.OrdinalIgnoreCase);
        if (isPreparedMeals)
        {
            if (rules.RequirePreparedTimestampForPreparedMeals && !input.PreparedAtUtc.HasValue)
            {
                return new OfferSafetyPolicyResult(
                    false,
                    "safety.prepared_timestamp_required",
                    "Preparation timestamp is required for prepared meals.");
            }

            if (input.PreparedAtUtc.HasValue &&
                utcNow - input.PreparedAtUtc.Value > TimeSpan.FromHours(rules.MaxPreparedAgeHoursForPreparedMeals))
            {
                return new OfferSafetyPolicyResult(
                    false,
                    "safety.prepared_age_exceeded",
                    $"Prepared meals older than {rules.MaxPreparedAgeHoursForPreparedMeals} hours cannot be published.");
            }
        }

        if (!input.BestBeforeUtc.HasValue || input.BestBeforeUtc.Value <= utcNow)
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.best_before_expired",
                "Best-before timestamp must be in the future at the time of publication.");
        }

        if (rules.MinRemainingShelfLifeMinutesAtPublish > 0 &&
            input.BestBeforeUtc.Value < utcNow.AddMinutes(rules.MinRemainingShelfLifeMinutesAtPublish))
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.insufficient_shelf_life",
                $"Offer must have at least {rules.MinRemainingShelfLifeMinutesAtPublish} minutes of remaining shelf life at publication.");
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
