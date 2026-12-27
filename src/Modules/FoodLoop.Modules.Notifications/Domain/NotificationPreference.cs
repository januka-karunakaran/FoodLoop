using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Domain;

/// <summary>
/// Per-user saved search and non-critical notification preferences (mandatory events are always delivered).
/// </summary>
public sealed class NotificationPreference
{
    public const int MaxCategoryFilterLength = 300;
    public const double MaxRadiusKm = 500d;

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public bool EmailOptIn { get; private set; }
    public bool RealtimeOptIn { get; private set; }
    public bool SavedSearchEnabled { get; private set; }
    public string? SavedCategoryFilter { get; private set; }
    public double? SavedLatitude { get; private set; }
    public double? SavedLongitude { get; private set; }
    public double? SavedRadiusKm { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private NotificationPreference()
    {
    }

    public static NotificationPreference CreateDefault(Guid accountId, DateTimeOffset utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            EmailOptIn = true,
            RealtimeOptIn = true,
            SavedSearchEnabled = false,
            UpdatedAtUtc = utcNow
        };

    public Result Update(
        bool emailOptIn,
        bool realtimeOptIn,
        bool savedSearchEnabled,
        string? savedCategoryFilter,
        double? savedLatitude,
        double? savedLongitude,
        double? savedRadiusKm,
        DateTimeOffset utcNow)
    {
        if (savedLatitude.HasValue != savedLongitude.HasValue)
        {
            return Result.Failure(new Error(
                "notifications.invalid_coordinates",
                "SavedLatitude and SavedLongitude must either both be provided or both be omitted."));
        }

        if (savedLatitude.HasValue && (savedLatitude.Value < -90d || savedLatitude.Value > 90d || double.IsNaN(savedLatitude.Value)))
        {
            return Result.Failure(new Error("notifications.invalid_coordinates", "SavedLatitude must be between -90 and 90."));
        }

        if (savedLongitude.HasValue && (savedLongitude.Value < -180d || savedLongitude.Value > 180d || double.IsNaN(savedLongitude.Value)))
        {
            return Result.Failure(new Error("notifications.invalid_coordinates", "SavedLongitude must be between -180 and 180."));
        }

        if (savedRadiusKm.HasValue && (savedRadiusKm.Value <= 0d || savedRadiusKm.Value > MaxRadiusKm || double.IsNaN(savedRadiusKm.Value)))
        {
            return Result.Failure(new Error("notifications.invalid_radius", $"SavedRadiusKm must be in (0, {MaxRadiusKm}]."));
        }

        string? normalizedCategories = null;
        if (!string.IsNullOrWhiteSpace(savedCategoryFilter))
        {
            var trimmed = savedCategoryFilter.Trim();
            if (trimmed.Length > MaxCategoryFilterLength)
            {
                return Result.Failure(new Error(
                    "notifications.invalid_categories",
                    $"SavedCategoryFilter cannot exceed {MaxCategoryFilterLength} characters."));
            }

            normalizedCategories = trimmed;
        }

        EmailOptIn = emailOptIn;
        RealtimeOptIn = realtimeOptIn;
        SavedSearchEnabled = savedSearchEnabled;
        SavedCategoryFilter = normalizedCategories;
        SavedLatitude = savedLatitude;
        SavedLongitude = savedLongitude;
        SavedRadiusKm = savedRadiusKm;
        UpdatedAtUtc = utcNow;
        return Result.Success();
    }

    public bool AllowsEmailDelivery(NotificationEventType eventType, bool isMandatory)
        => isMandatory || NotificationMessage.IsMandatoryByPolicy(eventType) || EmailOptIn;

    public bool AllowsRealtimeDelivery(NotificationEventType eventType, bool isMandatory)
        => isMandatory || NotificationMessage.IsMandatoryByPolicy(eventType) || RealtimeOptIn;
}
