using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Discovery.Application;

/// <summary>
/// Enforces recipient discovery visibility rules, excluding expired, hidden, unattested, or unavailable offers.
/// </summary>
public static class OfferVisibilityPolicy
{
    public static bool IsVisible(OfferDiscoveryCandidate candidate, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (candidate.Status is not ("Published" or "PartiallyReserved"))
        {
            return false;
        }

        if (candidate.AvailableQuantity <= 0m)
        {
            return false;
        }

        if (!candidate.ExpiresAtUtc.HasValue || candidate.ExpiresAtUtc.Value <= utcNow)
        {
            return false;
        }

        if (!candidate.PickupWindowEndUtc.HasValue || candidate.PickupWindowEndUtc.Value <= utcNow)
        {
            return false;
        }

        if (candidate.BestBeforeUtc.HasValue && candidate.BestBeforeUtc.Value <= utcNow)
        {
            return false;
        }

        if (!candidate.DonorSafetyAttestationConfirmed)
        {
            return false;
        }

        return true;
    }
}
