using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Moderation.Application;

public sealed record PlatformPolicyDto(
    string PolicyKey,
    string Category,
    string Value,
    string DefaultValue,
    bool IsOverridden,
    string Description,
    Guid? UpdatedByAccountId,
    DateTimeOffset? UpdatedAtUtc);

public sealed record UpdatePlatformPolicyRequest(
    string Value,
    string Reason);

public sealed record PolicyAuditDto(
    Guid Id,
    string PolicyKey,
    Guid ActorAccountId,
    string PreviousValue,
    string NewValue,
    string Reason,
    DateTimeOffset OccurredAtUtc);

public interface IPlatformPolicyService
{
    Task<IReadOnlyList<PlatformPolicyDto>> GetEffectivePoliciesAsync(CancellationToken cancellationToken);

    Task<Result<PlatformPolicyDto>> UpdatePolicyAsync(
        Guid adminAccountId,
        string policyKey,
        UpdatePlatformPolicyRequest request,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<PolicyAuditDto>>> GetPolicyAuditAsync(
        string policyKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages administrator policy/category configuration with safe defaults and immutable audit logging.
/// </summary>
public sealed class PlatformPolicyService(
    IPlatformPolicyRepository repository,
    TimeProvider timeProvider) : IPlatformPolicyService
{
    public async Task<IReadOnlyList<PlatformPolicyDto>> GetEffectivePoliciesAsync(CancellationToken cancellationToken)
    {
        var overrides = (await repository.ListAllAsync(cancellationToken))
            .ToDictionary(p => p.PolicyKey, StringComparer.OrdinalIgnoreCase);

        return PlatformPolicyDefaults.Definitions.Values
            .OrderBy(d => d.Key, StringComparer.Ordinal)
            .Select(def => overrides.TryGetValue(def.Key, out var custom)
                ? new PlatformPolicyDto(
                    def.Key,
                    def.Category,
                    custom.PolicyValue,
                    def.DefaultValue,
                    true,
                    def.Description,
                    custom.UpdatedByAccountId,
                    custom.UpdatedAtUtc)
                : new PlatformPolicyDto(
                    def.Key,
                    def.Category,
                    def.DefaultValue,
                    def.DefaultValue,
                    false,
                    def.Description,
                    null,
                    null))
            .ToList();
    }

    public async Task<Result<PlatformPolicyDto>> UpdatePolicyAsync(
        Guid adminAccountId,
        string policyKey,
        UpdatePlatformPolicyRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (adminAccountId == Guid.Empty || string.IsNullOrWhiteSpace(policyKey))
        {
            return Result.Failure<PlatformPolicyDto>(
                new Error("moderation.invalid_identifiers", "AdminAccountId and PolicyKey are required."));
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Result.Failure<PlatformPolicyDto>(
                new Error("moderation.invalid_policy_reason", "A reason is required when updating platform policy."));
        }

        var validated = PlatformPolicyDefaults.ValidateValue(policyKey.Trim(), request.Value);
        if (validated.IsFailure)
        {
            return Result.Failure<PlatformPolicyDto>(validated.Error);
        }

        var def = PlatformPolicyDefaults.Definitions[policyKey.Trim()];
        var now = timeProvider.GetUtcNow();
        var saved = await repository.UpsertWithAuditAsync(
            def,
            validated.Value,
            adminAccountId,
            request.Reason.Trim(),
            now,
            cancellationToken);

        if (saved.IsFailure)
        {
            return Result.Failure<PlatformPolicyDto>(saved.Error);
        }

        return Result.Success(new PlatformPolicyDto(
            def.Key,
            def.Category,
            saved.Value.PolicyValue,
            def.DefaultValue,
            true,
            def.Description,
            saved.Value.UpdatedByAccountId,
            saved.Value.UpdatedAtUtc));
    }

    public async Task<Result<IReadOnlyList<PolicyAuditDto>>> GetPolicyAuditAsync(
        string policyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(policyKey) || !PlatformPolicyDefaults.Definitions.TryGetValue(policyKey.Trim(), out var def))
        {
            return Result.Failure<IReadOnlyList<PolicyAuditDto>>(
                new Error("moderation.unknown_policy_key", $"Policy key '{policyKey}' is not recognized."));
        }

        var audits = await repository.ListAuditByKeyAsync(def.Key, cancellationToken);
        return Result.Success<IReadOnlyList<PolicyAuditDto>>(audits
            .Select(a => new PolicyAuditDto(
                a.Id,
                a.PolicyKey,
                a.ActorAccountId,
                a.PreviousValue,
                a.NewValue,
                a.Reason,
                a.OccurredAtUtc))
            .ToList());
    }
}
