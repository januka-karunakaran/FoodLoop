using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Domain;

namespace FoodLoop.UnitTests;

public sealed class SafetyListingPolicyTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EvaluateRule_ShouldDenyProhibitedCategory_BlockedKeywords_AndUnconfiguredWhenConfigured()
    {
        // Unconfigured category when DenyUnconfiguredCategories = true -> denied
        var unconfiguredDenied = SafetyListingPolicyService.EvaluateRule(
            "PREPARED_MEALS",
            "Lunch",
            "Rice",
            denyUnconfiguredCategories: true,
            rule: null);
        Assert.False(unconfiguredDenied.IsAllowed);
        Assert.Equal("safety.category_unconfigured", unconfiguredDenied.FailureCode);

        // Prohibited category -> denied
        var prohibitedRule = SafetyListingPolicyRule.Create(
            "PREPARED_MEALS",
            isPublishingPermitted: false,
            blockedKeywordsCsv: null,
            restrictionReason: "Temporarily paused for pilot review.",
            Guid.NewGuid(),
            FixedNow);
        var prohibitedResult = SafetyListingPolicyService.EvaluateRule(
            "PREPARED_MEALS",
            "Lunch",
            "Rice",
            denyUnconfiguredCategories: false,
            prohibitedRule);
        Assert.False(prohibitedResult.IsAllowed);
        Assert.Equal("safety.category_prohibited", prohibitedResult.FailureCode);

        // Permitted category with blocked keyword match -> denied
        var keywordRule = SafetyListingPolicyRule.Create(
            "DAIRY_CHILLED",
            isPublishingPermitted: true,
            blockedKeywordsCsv: "raw milk, unpasteurized",
            restrictionReason: null,
            Guid.NewGuid(),
            FixedNow);
        var keywordMatch = SafetyListingPolicyService.EvaluateRule(
            "DAIRY_CHILLED",
            "Farm Fresh Unpasteurized Milk",
            "Collected this morning",
            denyUnconfiguredCategories: true,
            keywordRule);
        Assert.False(keywordMatch.IsAllowed);
        Assert.Equal("safety.prohibited_keyword_matched", keywordMatch.FailureCode);

        // Clean listing -> allowed
        var clean = SafetyListingPolicyService.EvaluateRule(
            "DAIRY_CHILLED",
            "Pasteurized Whole Milk",
            "Sealed cartons",
            denyUnconfiguredCategories: true,
            keywordRule);
        Assert.True(clean.IsAllowed);
    }
}
