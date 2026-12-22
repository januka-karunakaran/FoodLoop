using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Discovery.Application;

/// <summary>
/// Applies dietary/allergen exclusion and collection time-window filters without unsafe allergen-free inference.
/// </summary>
public static class OfferDietaryAndTimeFilter
{
    private static readonly string[] UnknownOrAmbiguousMarkers =
    [
        "unknown",
        "notprovided",
        "not provided",
        "unspecified",
        "may contain",
        "maycontain",
        "traces",
        "n/a"
    ];

    public static bool Matches(
        OfferDiscoveryCandidate candidate,
        string? excludeAllergen,
        bool includeUnknownAllergenDisclosures,
        DateTimeOffset? pickupAfterUtc,
        DateTimeOffset? pickupBeforeUtc)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (pickupAfterUtc.HasValue
            && (!candidate.PickupWindowEndUtc.HasValue || candidate.PickupWindowEndUtc.Value <= pickupAfterUtc.Value))
        {
            return false;
        }

        if (pickupBeforeUtc.HasValue
            && (!candidate.PickupWindowStartUtc.HasValue || candidate.PickupWindowStartUtc.Value >= pickupBeforeUtc.Value))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(excludeAllergen))
        {
            return true;
        }

        var allergenToExclude = excludeAllergen.Trim();
        var disclosure = candidate.AllergenInfo?.Trim();

        if (string.IsNullOrWhiteSpace(disclosure))
        {
            return includeUnknownAllergenDisclosures;
        }

        if (disclosure.Contains(allergenToExclude, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var isUnknownOrAmbiguous = UnknownOrAmbiguousMarkers.Any(marker =>
            disclosure.Contains(marker, StringComparison.OrdinalIgnoreCase));

        if (isUnknownOrAmbiguous)
        {
            return includeUnknownAllergenDisclosures;
        }

        return true;
    }
}
