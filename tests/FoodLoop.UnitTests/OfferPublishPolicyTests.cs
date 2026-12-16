using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Safety.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class OfferPublishPolicyTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BlockingDefaultOfferSafetyPolicy_ShouldBlockPublicationUntilWired()
    {
        var blockingPolicy = new BlockingDefaultOfferSafetyPolicy();
        var input = new OfferSafetyPolicyInput(
            "BAKERY_PASTRY",
            false,
            "Ambient",
            "Contains wheat",
            FixedNow.AddHours(-1),
            FixedNow.AddHours(6),
            FixedNow.AddHours(3),
            DonorSafetyAttestationConfirmed: true);

        var result = blockingPolicy.EvaluateForPublish(input, FixedNow);

        Assert.False(result.IsAllowed);
        Assert.Equal("offers.safety_policy_unwired", result.FailureCode);
    }

    [Fact]
    public void OfferSafetyPolicy_ShouldEnforceAttestationColdChainAndBestBefore()
    {
        var policy = new OfferSafetyPolicy();

        // Missing attestation
        var noAttestation = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput("BAKERY_PASTRY", false, "Ambient", "Wheat", null, FixedNow.AddHours(5), FixedNow.AddHours(3), false),
            FixedNow);
        Assert.False(noAttestation.IsAllowed);
        Assert.Equal("safety.attestation_required", noAttestation.FailureCode);

        // Cold-chain category stored Ambient
        var coldChainViolation = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput("PREPARED_MEALS", true, "Ambient", "Soy", FixedNow.AddMinutes(-15), FixedNow.AddHours(5), FixedNow.AddHours(3), true),
            FixedNow);
        Assert.False(coldChainViolation.IsAllowed);
        Assert.Equal("safety.cold_chain_required", coldChainViolation.FailureCode);

        // Best-before earlier than pickup window end
        var expiresTooSoon = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput("PREPARED_MEALS", true, "HotHeld", "Soy", FixedNow.AddMinutes(-15), FixedNow.AddHours(2), FixedNow.AddHours(3), true),
            FixedNow);
        Assert.False(expiresTooSoon.IsAllowed);
        Assert.Equal("safety.best_before_before_pickup_end", expiresTooSoon.FailureCode);

        // Valid hot-held prepared meal
        var valid = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput("PREPARED_MEALS", true, "HotHeld", "Soy", FixedNow.AddMinutes(-15), FixedNow.AddHours(5), FixedNow.AddHours(3), true),
            FixedNow);
        Assert.True(valid.IsAllowed);
    }
}
