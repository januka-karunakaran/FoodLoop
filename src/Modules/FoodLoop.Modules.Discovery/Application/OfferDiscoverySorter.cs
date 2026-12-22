using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Discovery.Application;

public enum DiscoverySortBy
{
    ExpiryAsc = 0,
    DistanceAsc = 1,
    QuantityDesc = 2,
    BestMatch = 3
}

/// <summary>
/// Provides deterministic ordering with stable OfferId tie-breakers for paginated discovery results.
/// </summary>
public static class OfferDiscoverySorter
{
    public static IReadOnlyList<OfferDiscoveryCandidate> Sort(
        IEnumerable<OfferDiscoveryCandidate> items,
        DiscoverySortBy sortBy)
    {
        ArgumentNullException.ThrowIfNull(items);

        return sortBy switch
        {
            DiscoverySortBy.DistanceAsc => items
                .OrderBy(i => i.DistanceMeters ?? double.MaxValue)
                .ThenBy(i => i.ExpiresAtUtc ?? DateTimeOffset.MaxValue)
                .ThenBy(i => i.OfferId)
                .ToList(),

            DiscoverySortBy.QuantityDesc => items
                .OrderByDescending(i => i.AvailableQuantity)
                .ThenBy(i => i.ExpiresAtUtc ?? DateTimeOffset.MaxValue)
                .ThenBy(i => i.OfferId)
                .ToList(),

            _ => items
                .OrderBy(i => i.ExpiresAtUtc ?? DateTimeOffset.MaxValue)
                .ThenBy(i => i.DistanceMeters ?? double.MaxValue)
                .ThenBy(i => i.OfferId)
                .ToList()
        };
    }
}
