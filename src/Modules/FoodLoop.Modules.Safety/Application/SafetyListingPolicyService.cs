using FoodLoop.Modules.Safety.Domain;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Safety.Application;

public sealed record UpsertCategoryListingPolicyRequest(
    bool IsPublishingPermitted,
    string? BlockedKeywordsCsv,
    string? RestrictionReason);

public sealed record UpdateSafetyPolicySettingsRequest(bool DenyUnconfiguredCategories);

public sealed record CategoryListingPolicyResponse(
    Guid Id,
    string CategoryCode,
    bool IsPublishingPermitted,
    string? BlockedKeywordsCsv,
    string? RestrictionReason,
    DateTimeOffset UpdatedAtUtc);

public sealed record SafetyListingPoliciesResponse(
    bool DenyUnconfiguredCategories,
    IReadOnlyList<CategoryListingPolicyResponse> Rules);

public interface ISafetyListingPolicyService
{
    Task<SafetyListingPoliciesResponse> GetPoliciesAsync(CancellationToken cancellationToken);

    Task<Result<CategoryListingPolicyResponse>> UpsertCategoryRuleAsync(
        string categoryCode,
        UpsertCategoryListingPolicyRequest request,
        Guid adminAccountId,
        CancellationToken cancellationToken);

    Task<Result<SafetyListingPoliciesResponse>> UpdateSettingsAsync(
        UpdateSafetyPolicySettingsRequest request,
        Guid adminAccountId,
        CancellationToken cancellationToken);

    Task<OfferSafetyPolicyResult> EvaluateListingRestrictionAsync(
        string categoryCode,
        string title,
        string description,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages admin-configured prohibited food categories, blocked keywords, and unconfigured-category denial policies.
/// </summary>
public sealed class SafetyListingPolicyService(
    SafetyDbContext dbContext,
    TimeProvider timeProvider) : ISafetyListingPolicyService
{
    public async Task<SafetyListingPoliciesResponse> GetPoliciesAsync(CancellationToken cancellationToken)
    {
        var settings = await dbContext.PolicySettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Key == SafetyPolicySettings.DefaultKey, cancellationToken);

        var rules = await dbContext.ListingPolicyRules
            .AsNoTracking()
            .OrderBy(r => r.CategoryCode)
            .Select(r => new CategoryListingPolicyResponse(
                r.Id,
                r.CategoryCode,
                r.IsPublishingPermitted,
                r.BlockedKeywordsCsv,
                r.RestrictionReason,
                r.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

        return new SafetyListingPoliciesResponse(
            settings?.DenyUnconfiguredCategories ?? false,
            rules);
    }

    public async Task<Result<CategoryListingPolicyResponse>> UpsertCategoryRuleAsync(
        string categoryCode,
        UpsertCategoryListingPolicyRequest request,
        Guid adminAccountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(categoryCode))
        {
            return Result.Failure<CategoryListingPolicyResponse>(
                new Error("safety.invalid_category", "Category code is required."));
        }

        var normalizedCode = categoryCode.Trim().ToUpperInvariant();
        var now = timeProvider.GetUtcNow();

        var existing = await dbContext.ListingPolicyRules
            .SingleOrDefaultAsync(r => r.CategoryCode == normalizedCode, cancellationToken);

        try
        {
            if (existing is null)
            {
                existing = SafetyListingPolicyRule.Create(
                    normalizedCode,
                    request.IsPublishingPermitted,
                    request.BlockedKeywordsCsv,
                    request.RestrictionReason,
                    adminAccountId,
                    now);
                dbContext.ListingPolicyRules.Add(existing);
            }
            else
            {
                existing.Update(
                    request.IsPublishingPermitted,
                    request.BlockedKeywordsCsv,
                    request.RestrictionReason,
                    adminAccountId,
                    now);
            }
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<CategoryListingPolicyResponse>(
                new Error("safety.invalid_policy_rule", ex.Message));
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(new CategoryListingPolicyResponse(
            existing.Id,
            existing.CategoryCode,
            existing.IsPublishingPermitted,
            existing.BlockedKeywordsCsv,
            existing.RestrictionReason,
            existing.UpdatedAtUtc));
    }

    public async Task<Result<SafetyListingPoliciesResponse>> UpdateSettingsAsync(
        UpdateSafetyPolicySettingsRequest request,
        Guid adminAccountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = timeProvider.GetUtcNow();
        var settings = await dbContext.PolicySettings
            .SingleOrDefaultAsync(s => s.Key == SafetyPolicySettings.DefaultKey, cancellationToken);

        if (settings is null)
        {
            settings = SafetyPolicySettings.CreateDefault(
                request.DenyUnconfiguredCategories,
                adminAccountId,
                now);
            dbContext.PolicySettings.Add(settings);
        }
        else
        {
            settings.Update(request.DenyUnconfiguredCategories, adminAccountId, now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(await GetPoliciesAsync(cancellationToken));
    }

    public async Task<OfferSafetyPolicyResult> EvaluateListingRestrictionAsync(
        string categoryCode,
        string title,
        string description,
        CancellationToken cancellationToken)
    {
        var normalizedCode = categoryCode.Trim().ToUpperInvariant();
        var settings = await dbContext.PolicySettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Key == SafetyPolicySettings.DefaultKey, cancellationToken);

        var rule = await dbContext.ListingPolicyRules
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.CategoryCode == normalizedCode, cancellationToken);

        return EvaluateRule(
            normalizedCode,
            title,
            description,
            settings?.DenyUnconfiguredCategories ?? false,
            rule);
    }

    public static OfferSafetyPolicyResult EvaluateRule(
        string categoryCode,
        string title,
        string description,
        bool denyUnconfiguredCategories,
        SafetyListingPolicyRule? rule)
    {
        if (rule is null)
        {
            if (denyUnconfiguredCategories)
            {
                return new OfferSafetyPolicyResult(
                    false,
                    "safety.category_unconfigured",
                    $"Food category '{categoryCode}' is not configured for publishing under current safety policy.");
            }

            return new OfferSafetyPolicyResult(true, null, null);
        }

        if (!rule.IsPublishingPermitted)
        {
            return new OfferSafetyPolicyResult(
                false,
                "safety.category_prohibited",
                rule.RestrictionReason ?? $"Food category '{categoryCode}' is prohibited from publishing.");
        }

        var combinedText = $"{title} {description}";
        foreach (var keyword in rule.GetBlockedKeywords())
        {
            if (combinedText.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return new OfferSafetyPolicyResult(
                    false,
                    "safety.prohibited_keyword_matched",
                    $"Listing contains prohibited food safety keyword '{keyword}'.");
            }
        }

        return new OfferSafetyPolicyResult(true, null, null);
    }
}
