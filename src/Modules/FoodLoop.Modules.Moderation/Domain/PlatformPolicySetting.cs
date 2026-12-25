using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Safe configuration defaults and validation rules for FoodLoop platform policies and category controls.
/// </summary>
public static class PlatformPolicyDefaults
{
    public sealed record PolicyDefaultDefinition(
        string Key,
        string Category,
        string DefaultValue,
        string Description,
        int? MinIntValue = null,
        int? MaxIntValue = null);

    public static readonly IReadOnlyDictionary<string, PolicyDefaultDefinition> Definitions =
        new Dictionary<string, PolicyDefaultDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["safety.high_risk_categories"] = new(
                "safety.high_risk_categories",
                "Safety",
                "PreparedMeals,DairyAndEggs",
                "Food categories requiring strict cold-chain/handling checks."),
            ["claims.max_active_per_recipient"] = new(
                "claims.max_active_per_recipient",
                "Claims",
                "10",
                "Maximum concurrent active claims per recipient organization.",
                MinIntValue: 1,
                MaxIntValue: 100),
            ["claims.default_reservation_ttl_minutes"] = new(
                "claims.default_reservation_ttl_minutes",
                "Claims",
                "60",
                "Default reservation expiry window in minutes.",
                MinIntValue: 5,
                MaxIntValue: 1440),
            ["moderation.max_reports_per_window"] = new(
                "moderation.max_reports_per_window",
                "Moderation",
                "5",
                "Maximum issue reports allowed per user in a 15-minute window.",
                MinIntValue: 1,
                MaxIntValue: 50),
            ["offers.allowed_categories"] = new(
                "offers.allowed_categories",
                "Categories",
                "BakeryAndPastry,FreshProduce,PreparedMeals,PackagedDryGoods,DairyAndEggs,Beverages",
                "Enabled offer food categories.")
        };

    public static Result<string> ValidateValue(string key, string value)
    {
        if (!Definitions.TryGetValue(key, out var def))
        {
            return Result.Failure<string>(new Error("moderation.unknown_policy_key", $"Policy key '{key}' is not recognized."));
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return Result.Failure<string>(new Error("moderation.invalid_policy_value", "Policy value cannot be empty."));
        }

        var trimmed = value.Trim();
        if (trimmed.Length > PlatformPolicySetting.MaxValueLength)
        {
            return Result.Failure<string>(new Error(
                "moderation.invalid_policy_value",
                $"Policy value cannot exceed {PlatformPolicySetting.MaxValueLength} characters."));
        }

        if (def.MinIntValue.HasValue && def.MaxIntValue.HasValue)
        {
            if (!int.TryParse(trimmed, out var parsed) || parsed < def.MinIntValue.Value || parsed > def.MaxIntValue.Value)
            {
                return Result.Failure<string>(new Error(
                    "moderation.invalid_policy_value",
                    $"Policy '{def.Key}' must be an integer between {def.MinIntValue.Value} and {def.MaxIntValue.Value}."));
            }
        }

        return Result.Success(trimmed);
    }
}

/// <summary>
/// Persisted override for a platform policy or category configuration setting.
/// </summary>
public sealed class PlatformPolicySetting
{
    public const int MaxKeyLength = 100;
    public const int MaxCategoryLength = 64;
    public const int MaxValueLength = 1000;
    public const int MaxDescriptionLength = 500;

    public Guid Id { get; private set; }
    public string PolicyKey { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public string PolicyValue { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public Guid UpdatedByAccountId { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public long ConcurrencyVersion { get; private set; }

    private PlatformPolicySetting()
    {
    }

    public static PlatformPolicySetting CreateFromDefinition(
        PlatformPolicyDefaults.PolicyDefaultDefinition definition,
        string value,
        Guid adminAccountId,
        DateTimeOffset utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            PolicyKey = definition.Key,
            Category = definition.Category,
            PolicyValue = value,
            Description = definition.Description,
            UpdatedByAccountId = adminAccountId,
            UpdatedAtUtc = utcNow,
            ConcurrencyVersion = 1
        };

    public void UpdateValue(string newValue, Guid adminAccountId, DateTimeOffset utcNow)
    {
        PolicyValue = newValue;
        UpdatedByAccountId = adminAccountId;
        UpdatedAtUtc = utcNow;
        ConcurrencyVersion++;
    }
}

/// <summary>
/// Append-only audit record for administrator policy and category configuration changes.
/// </summary>
public sealed class PolicyAuditRecord
{
    public const int MaxReasonLength = 500;

    public Guid Id { get; private set; }
    public string PolicyKey { get; private set; } = string.Empty;
    public Guid ActorAccountId { get; private set; }
    public string PreviousValue { get; private set; } = string.Empty;
    public string NewValue { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private PolicyAuditRecord()
    {
    }

    public static PolicyAuditRecord Create(
        string policyKey,
        Guid actorAccountId,
        string previousValue,
        string newValue,
        string reason,
        DateTimeOffset occurredAtUtc)
    {
        var trimmedReason = reason.Trim();
        if (trimmedReason.Length > MaxReasonLength)
        {
            trimmedReason = trimmedReason[..MaxReasonLength];
        }

        return new PolicyAuditRecord
        {
            Id = Guid.NewGuid(),
            PolicyKey = policyKey,
            ActorAccountId = actorAccountId,
            PreviousValue = previousValue,
            NewValue = newValue,
            Reason = trimmedReason,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
