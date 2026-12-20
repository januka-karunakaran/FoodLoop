using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Options;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class SafetyValidationMatrixTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EvaluateForPublish_PreparedMealsMatrix_ShouldEnforcePreparedTimestampAndMaxAge()
    {
        var policy = new OfferSafetyPolicy();

        // Missing PreparedAtUtc -> rejected
        var missingPrepared = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                "PREPARED_MEALS",
                true,
                "HotHeld",
                "Contains soy",
                null,
                FixedNow.AddHours(4),
                FixedNow.AddHours(3),
                true,
                "Keep above 60C"),
            FixedNow);
        Assert.False(missingPrepared.IsAllowed);
        Assert.Equal("safety.prepared_timestamp_required", missingPrepared.FailureCode);

        // Prepared 25 hours ago (exceeds default 24h) -> rejected
        var stalePrepared = policy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                "PREPARED_MEALS",
                true,
                "HotHeld",
                "Contains soy",
                FixedNow.AddHours(-25),
                FixedNow.AddHours(4),
                FixedNow.AddHours(3),
                true,
                "Keep above 60C"),
            FixedNow);
        Assert.False(stalePrepared.IsAllowed);
        Assert.Equal("safety.prepared_age_exceeded", stalePrepared.FailureCode);
    }

    [Fact]
    public void EvaluateForPublish_ConfigurableHandlingNotesAndShelfLife_ShouldHonorOptions()
    {
        var strictPolicy = new OfferSafetyPolicy(Microsoft.Extensions.Options.Options.Create(new SafetyValidationOptions
        {
            RequireHandlingNotesForColdChain = true,
            MinRemainingShelfLifeMinutesAtPublish = 60
        }));

        // Missing handling notes for cold-chain category -> rejected
        var noNotes = strictPolicy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                "DAIRY_CHILLED",
                true,
                "Chilled",
                "Contains milk",
                null,
                FixedNow.AddHours(4),
                FixedNow.AddHours(3),
                true,
                null),
            FixedNow);
        Assert.False(noNotes.IsAllowed);
        Assert.Equal("safety.handling_notes_required", noNotes.FailureCode);

        // Insufficient shelf life (< 60 minutes) -> rejected
        var shortShelfLife = strictPolicy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                "DAIRY_CHILLED",
                true,
                "Chilled",
                "Contains milk",
                null,
                FixedNow.AddMinutes(45),
                FixedNow.AddMinutes(30),
                true,
                "Keep refrigerated below 4C"),
            FixedNow);
        Assert.False(shortShelfLife.IsAllowed);
        Assert.Equal("safety.insufficient_shelf_life", shortShelfLife.FailureCode);

        // All required fields satisfied -> allowed
        var valid = strictPolicy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                "DAIRY_CHILLED",
                true,
                "Chilled",
                "Contains milk",
                null,
                FixedNow.AddHours(2),
                FixedNow.AddHours(1),
                true,
                "Keep refrigerated below 4C"),
            FixedNow);
        Assert.True(valid.IsAllowed);
    }
}
