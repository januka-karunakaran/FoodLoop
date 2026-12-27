using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

/// <summary>
/// Matches newly published offers against saved search preferences and emits public-safe alerts.
/// </summary>
public sealed class MatchingOfferAlertService(
    INotificationPreferenceRepository preferenceRepository,
    INotificationRepository notificationRepository,
    INotificationEventPublisher eventPublisher) : IMatchingOfferAlertPublisher
{
    public async Task<Result<int>> NotifyMatchingSubscribersAsync(
        PublishedOfferAlertContext offer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);

        if (offer.OfferId == Guid.Empty)
        {
            return Result.Failure<int>(new Error("notifications.invalid_offer", "OfferId is required."));
        }

        var dedupKey = $"match:{offer.OfferId:N}";
        if (await notificationRepository.ExistsOutboxByDeduplicationKeyAsync(dedupKey, cancellationToken))
        {
            return Result.Success(0);
        }

        var subscribers = await preferenceRepository.ListMatchingSubscribersAsync(cancellationToken);
        var matchedAccountIds = new List<Guid>();

        foreach (var pref in subscribers)
        {
            if (MatchesPreference(pref, offer))
            {
                matchedAccountIds.Add(pref.AccountId);
            }
        }

        if (matchedAccountIds.Count == 0)
        {
            return Result.Success(0);
        }

        var area = string.IsNullOrWhiteSpace(offer.PublicAreaLabel) ? "your area" : offer.PublicAreaLabel.Trim();
        var title = $"New surplus food match: {offer.Title.Trim()}";
        var body = $"{offer.AvailableQuantity} {offer.UnitCode} available in {area} ({offer.Category}). Open FoodLoop to review and claim.";

        return await eventPublisher.PublishAsync(new NotificationEventPayload(
            NotificationEventType.MatchingOfferPublished,
            matchedAccountIds,
            title,
            body,
            "Offer",
            offer.OfferId,
            IsMandatory: false,
            DeduplicationKey: dedupKey), cancellationToken);
    }

    internal static bool MatchesPreference(NotificationPreference pref, PublishedOfferAlertContext offer)
    {
        if (!pref.SavedSearchEnabled)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(pref.SavedCategoryFilter))
        {
            var categories = pref.SavedCategoryFilter
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (categories.Length > 0 && !categories.Contains(offer.Category, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (pref.SavedLatitude.HasValue && pref.SavedLongitude.HasValue)
        {
            var maxRadiusKm = pref.SavedRadiusKm ?? 25d;
            var distanceKm = ComputeHaversineKm(
                pref.SavedLatitude.Value,
                pref.SavedLongitude.Value,
                offer.Latitude,
                offer.Longitude);

            if (distanceKm > maxRadiusKm)
            {
                return false;
            }
        }

        return true;
    }

    private static double ComputeHaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371.0;
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return EarthRadiusKm * c;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}
