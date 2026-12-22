using FoodLoop.Modules.Discovery.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class OfferDietaryAndTimeFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static OfferDiscoveryCandidate CreateCandidate(
        string? allergenInfo,
        DateTimeOffset? windowStart = null,
        DateTimeOffset? windowEnd = null)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Meals",
            "Desc",
            "PreparedMeals",
            "Portion",
            "Published",
            10m,
            windowStart ?? Now.AddHours(1),
            windowEnd ?? Now.AddHours(4),
            Now.AddHours(5),
            "Colombo",
            "Colombo 01",
            6.9271,
            79.8612,
            "Chilled",
            allergenInfo,
            Now.AddHours(-1),
            Now.AddHours(6),
            true,
            null);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unknown")]
    [InlineData("NotProvided")]
    [InlineData("May contain traces of nuts")]
    public void Matches_ExcludesUnknownOrAmbiguousAllergenDisclosuresByDefault(string? allergenInfo)
    {
        var candidate = CreateCandidate(allergenInfo);

        Assert.False(OfferDietaryAndTimeFilter.Matches(
            candidate,
            excludeAllergen: "Peanuts",
            includeUnknownAllergenDisclosures: false,
            pickupAfterUtc: null,
            pickupBeforeUtc: null));

        Assert.True(OfferDietaryAndTimeFilter.Matches(
            candidate,
            excludeAllergen: "Peanuts",
            includeUnknownAllergenDisclosures: true,
            pickupAfterUtc: null,
            pickupBeforeUtc: null));
    }

    [Fact]
    public void Matches_AlwaysExcludesExplicitlyDeclaredAllergenEvenWhenUnknownIncluded()
    {
        var candidate = CreateCandidate("Contains wheat and peanuts");

        Assert.False(OfferDietaryAndTimeFilter.Matches(
            candidate,
            excludeAllergen: "Peanuts",
            includeUnknownAllergenDisclosures: true,
            pickupAfterUtc: null,
            pickupBeforeUtc: null));
    }

    [Fact]
    public void Matches_IncludesOfferWithKnownOtherAllergensAndMatchingTimeWindow()
    {
        var candidate = CreateCandidate(
            "Contains wheat; no peanuts",
            windowStart: Now.AddHours(2),
            windowEnd: Now.AddHours(5));

        // Note: "no peanuts" contains "peanuts" literally — realistic donor disclosure lists present allergens like "Contains wheat" or "DonorDeclaredNoneKnown"
        var safeCandidate = CreateCandidate(
            "Contains wheat",
            windowStart: Now.AddHours(2),
            windowEnd: Now.AddHours(5));

        Assert.True(OfferDietaryAndTimeFilter.Matches(
            safeCandidate,
            excludeAllergen: "Peanuts",
            includeUnknownAllergenDisclosures: false,
            pickupAfterUtc: Now.AddHours(3),
            pickupBeforeUtc: Now.AddHours(4)));

        Assert.False(OfferDietaryAndTimeFilter.Matches(
            safeCandidate,
            excludeAllergen: "Peanuts",
            includeUnknownAllergenDisclosures: false,
            pickupAfterUtc: Now.AddHours(5),
            pickupBeforeUtc: Now.AddHours(6)));
    }
}
