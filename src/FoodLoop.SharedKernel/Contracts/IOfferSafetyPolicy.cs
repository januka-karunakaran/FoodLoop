namespace FoodLoop.SharedKernel.Contracts;

public sealed record OfferSafetyPolicyInput(
    string CategoryCode,
    bool RequiresColdChainByDefault,
    string? StorageCondition,
    string? AllergenInfo,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset? BestBeforeUtc,
    DateTimeOffset? PickupWindowEndUtc,
    bool DonorSafetyAttestationConfirmed,
    string? HandlingNotes = null);

public sealed record OfferSafetyPolicyResult(
    bool IsAllowed,
    string? FailureCode,
    string? FailureReason);

/// <summary>
/// Mandatory safety policy gate evaluated before an offer can transition to Published.
/// </summary>
public interface IOfferSafetyPolicy
{
    OfferSafetyPolicyResult EvaluateForPublish(OfferSafetyPolicyInput input, DateTimeOffset utcNow);
}
