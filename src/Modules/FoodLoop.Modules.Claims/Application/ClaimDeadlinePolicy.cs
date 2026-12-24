using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Claims.Application;

/// <summary>
/// Deterministic offer, pickup, and reservation deadline boundary rules.
/// </summary>
public static class ClaimDeadlinePolicy
{
    public static bool IsOfferExpired(
        DateTimeOffset offerExpiresAtUtc,
        DateTimeOffset pickupWindowEndUtc,
        DateTimeOffset utcNow)
        => utcNow >= offerExpiresAtUtc || utcNow >= pickupWindowEndUtc;

    public static Result<DateTimeOffset> ValidatePickupDeadline(
        DateTimeOffset? requestedPickupDeadlineUtc,
        DateTimeOffset pickupWindowEndUtc,
        int minLeadTimeBeforePickupEndMinutes,
        DateTimeOffset utcNow)
    {
        var pickupDeadline = requestedPickupDeadlineUtc ?? pickupWindowEndUtc;
        var minDeadline = utcNow.AddMinutes(minLeadTimeBeforePickupEndMinutes);

        if (pickupDeadline <= minDeadline || pickupDeadline > pickupWindowEndUtc)
        {
            return Result.Failure<DateTimeOffset>(new Error(
                "claims.invalid_pickup_deadline",
                "Requested pickup deadline must leave sufficient lead time and cannot exceed the offer pickup window end."));
        }

        return Result.Success(pickupDeadline);
    }

    public static DateTimeOffset ComputeHoldExpiry(
        DateTimeOffset pickupDeadlineUtc,
        int defaultHoldMinutes,
        DateTimeOffset utcNow)
    {
        var holdExpires = utcNow.AddMinutes(defaultHoldMinutes);
        return holdExpires > pickupDeadlineUtc ? pickupDeadlineUtc : holdExpires;
    }

    public static bool IsReservationExpired(
        DateTimeOffset holdExpiresAtUtc,
        DateTimeOffset pickupDeadlineUtc,
        DateTimeOffset utcNow)
        => utcNow >= holdExpiresAtUtc || utcNow >= pickupDeadlineUtc;
}
