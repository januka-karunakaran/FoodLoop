namespace FoodLoop.Modules.Safety.Domain;

/// <summary>
/// Admin-managed listing restriction rule for a food category.
/// </summary>
public sealed class SafetyListingPolicyRule
{
    private SafetyListingPolicyRule()
    {
    }

    public Guid Id { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public bool IsPublishingPermitted { get; private set; }

    public string? BlockedKeywordsCsv { get; private set; }

    public string? RestrictionReason { get; private set; }

    public Guid UpdatedByAccountId { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static SafetyListingPolicyRule Create(
        string categoryCode,
        bool isPublishingPermitted,
        string? blockedKeywordsCsv,
        string? restrictionReason,
        Guid updatedByAccountId,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(categoryCode))
        {
            throw new ArgumentException("Category code is required.", nameof(categoryCode));
        }

        if (updatedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("UpdatedByAccountId cannot be empty.", nameof(updatedByAccountId));
        }

        if (!isPublishingPermitted && string.IsNullOrWhiteSpace(restrictionReason))
        {
            throw new ArgumentException("Restriction reason is required when prohibiting a category.", nameof(restrictionReason));
        }

        return new SafetyListingPolicyRule
        {
            Id = Guid.NewGuid(),
            CategoryCode = categoryCode.Trim().ToUpperInvariant(),
            IsPublishingPermitted = isPublishingPermitted,
            BlockedKeywordsCsv = string.IsNullOrWhiteSpace(blockedKeywordsCsv) ? null : blockedKeywordsCsv.Trim(),
            RestrictionReason = string.IsNullOrWhiteSpace(restrictionReason) ? null : restrictionReason.Trim(),
            UpdatedByAccountId = updatedByAccountId,
            UpdatedAtUtc = utcNow
        };
    }

    public void Update(
        bool isPublishingPermitted,
        string? blockedKeywordsCsv,
        string? restrictionReason,
        Guid updatedByAccountId,
        DateTimeOffset utcNow)
    {
        if (updatedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("UpdatedByAccountId cannot be empty.", nameof(updatedByAccountId));
        }

        if (!isPublishingPermitted && string.IsNullOrWhiteSpace(restrictionReason))
        {
            throw new ArgumentException("Restriction reason is required when prohibiting a category.", nameof(restrictionReason));
        }

        IsPublishingPermitted = isPublishingPermitted;
        BlockedKeywordsCsv = string.IsNullOrWhiteSpace(blockedKeywordsCsv) ? null : blockedKeywordsCsv.Trim();
        RestrictionReason = string.IsNullOrWhiteSpace(restrictionReason) ? null : restrictionReason.Trim();
        UpdatedByAccountId = updatedByAccountId;
        UpdatedAtUtc = utcNow;
    }

    public IReadOnlyList<string> GetBlockedKeywords() =>
        string.IsNullOrWhiteSpace(BlockedKeywordsCsv)
            ? []
            : BlockedKeywordsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Global safety listing policy settings managed by administrators.
/// </summary>
public sealed class SafetyPolicySettings
{
    public const string DefaultKey = "DEFAULT";

    private SafetyPolicySettings()
    {
    }

    public string Key { get; private set; } = DefaultKey;

    public bool DenyUnconfiguredCategories { get; private set; }

    public Guid UpdatedByAccountId { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static SafetyPolicySettings CreateDefault(
        bool denyUnconfiguredCategories,
        Guid updatedByAccountId,
        DateTimeOffset utcNow) =>
        new()
        {
            Key = DefaultKey,
            DenyUnconfiguredCategories = denyUnconfiguredCategories,
            UpdatedByAccountId = updatedByAccountId,
            UpdatedAtUtc = utcNow
        };

    public void Update(bool denyUnconfiguredCategories, Guid updatedByAccountId, DateTimeOffset utcNow)
    {
        DenyUnconfiguredCategories = denyUnconfiguredCategories;
        UpdatedByAccountId = updatedByAccountId;
        UpdatedAtUtc = utcNow;
    }
}
