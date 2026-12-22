using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Discovery.Application;

public sealed record RankedOfferCandidate(
    OfferDiscoveryCandidate Candidate,
    double MatchScore);

/// <summary>
/// Computes deterministic, explainable match scores combining distance, urgency, capacity fit, and pickup feasibility.
/// </summary>
public static class OfferDiscoveryRanker
{
    public const double MaxDistancePoints = 35.0;
    public const double MaxUrgencyPoints = 30.0;
    public const double MaxCapacityPoints = 20.0;
    public const double MaxFeasibilityPoints = 15.0;

    public static IReadOnlyList<OfferDiscoveryCandidate> Rank(
        IEnumerable<OfferDiscoveryCandidate> candidates,
        DateTimeOffset utcNow,
        double maxRadiusMeters,
        decimal? recipientCapacityUnits = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        return candidates
            .Select(c => new RankedOfferCandidate(
                c,
                ComputeScore(c, utcNow, maxRadiusMeters, recipientCapacityUnits)))
            .OrderByDescending(r => r.MatchScore)
            .ThenBy(r => r.Candidate.ExpiresAtUtc ?? DateTimeOffset.MaxValue)
            .ThenBy(r => r.Candidate.OfferId)
            .Select(r => r.Candidate)
            .ToList();
    }

    public static double ComputeScore(
        OfferDiscoveryCandidate candidate,
        DateTimeOffset utcNow,
        double maxRadiusMeters,
        decimal? recipientCapacityUnits = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var distanceScore = ComputeDistanceScore(candidate.DistanceMeters, maxRadiusMeters);
        var urgencyScore = ComputeUrgencyScore(candidate.ExpiresAtUtc, utcNow);
        var capacityScore = ComputeCapacityScore(candidate.AvailableQuantity, recipientCapacityUnits);
        var feasibilityScore = ComputeFeasibilityScore(candidate.PickupWindowStartUtc, candidate.PickupWindowEndUtc, utcNow);

        return Math.Round(distanceScore + urgencyScore + capacityScore + feasibilityScore, 2, MidpointRounding.AwayFromZero);
    }

    private static double ComputeDistanceScore(double? distanceMeters, double maxRadiusMeters)
    {
        if (!distanceMeters.HasValue || maxRadiusMeters <= 0)
        {
            return MaxDistancePoints * 0.5;
        }

        var ratio = 1.0 - (distanceMeters.Value / maxRadiusMeters);
        return MaxDistancePoints * Math.Clamp(ratio, 0.0, 1.0);
    }

    private static double ComputeUrgencyScore(DateTimeOffset? expiresAtUtc, DateTimeOffset utcNow)
    {
        if (!expiresAtUtc.HasValue)
        {
            return 5.0;
        }

        var remainingHours = (expiresAtUtc.Value - utcNow).TotalHours;
        if (remainingHours <= 2.0)
        {
            return MaxUrgencyPoints;
        }

        if (remainingHours >= 24.0)
        {
            return 5.0;
        }

        var t = (remainingHours - 2.0) / 22.0;
        return MaxUrgencyPoints - (t * (MaxUrgencyPoints - 5.0));
    }

    private static double ComputeCapacityScore(decimal availableQuantity, decimal? recipientCapacityUnits)
    {
        if (recipientCapacityUnits.HasValue && recipientCapacityUnits.Value > 0m)
        {
            if (availableQuantity <= recipientCapacityUnits.Value)
            {
                var fillRatio = (double)(availableQuantity / recipientCapacityUnits.Value);
                return MaxCapacityPoints * Math.Clamp(fillRatio, 0.0, 1.0);
            }

            return MaxCapacityPoints * 0.5;
        }

        var defaultRatio = (double)availableQuantity / 20.0;
        return MaxCapacityPoints * Math.Clamp(defaultRatio, 0.1, 1.0);
    }

    private static double ComputeFeasibilityScore(
        DateTimeOffset? windowStartUtc,
        DateTimeOffset? windowEndUtc,
        DateTimeOffset utcNow)
    {
        if (!windowEndUtc.HasValue)
        {
            return 3.0;
        }

        var effectiveStart = windowStartUtc.HasValue && windowStartUtc.Value > utcNow
            ? windowStartUtc.Value
            : utcNow;

        var remainingMinutes = (windowEndUtc.Value - effectiveStart).TotalMinutes;
        if (remainingMinutes >= 60.0)
        {
            return MaxFeasibilityPoints;
        }

        if (remainingMinutes >= 30.0)
        {
            return 10.0;
        }

        return 3.0;
    }
}
