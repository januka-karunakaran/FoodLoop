using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;

namespace FoodLoop.UnitTests;

public sealed class ModerationPolicyManagementTests
{
    private sealed class InMemoryPolicyRepo : IPlatformPolicyRepository
    {
        public Dictionary<string, PlatformPolicySetting> Settings { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<PolicyAuditRecord> Audits { get; } = [];

        public Task<IReadOnlyList<PlatformPolicySetting>> ListAllAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PlatformPolicySetting>>(Settings.Values.ToList());

        public Task<IReadOnlyList<PolicyAuditRecord>> ListAuditByKeyAsync(string policyKey, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PolicyAuditRecord>>(Audits.Where(a => a.PolicyKey == policyKey).ToList());

        public Task<Result<PlatformPolicySetting>> UpsertWithAuditAsync(
            PlatformPolicyDefaults.PolicyDefaultDefinition definition,
            string newValue,
            Guid adminAccountId,
            string reason,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken)
        {
            var prev = Settings.TryGetValue(definition.Key, out var existing) ? existing.PolicyValue : definition.DefaultValue;
            if (existing is null)
            {
                existing = PlatformPolicySetting.CreateFromDefinition(definition, newValue, adminAccountId, utcNow);
                Settings[definition.Key] = existing;
            }
            else
            {
                existing.UpdateValue(newValue, adminAccountId, utcNow);
            }

            Audits.Add(PolicyAuditRecord.Create(definition.Key, adminAccountId, prev, newValue, reason, utcNow));
            return Task.FromResult(Result.Success(existing));
        }
    }

    [Fact]
    public async Task PlatformPolicyService_ProvidesSafeDefaults_ValidatesBounds_AndAuditsChanges()
    {
        var adminId = Guid.NewGuid();
        var repo = new InMemoryPolicyRepo();
        var service = new PlatformPolicyService(repo, TimeProvider.System);

        // 1. Safe defaults returned when no overrides exist
        var defaults = await service.GetEffectivePoliciesAsync(CancellationToken.None);
        Assert.Equal(PlatformPolicyDefaults.Definitions.Count, defaults.Count);
        Assert.All(defaults, p => Assert.False(p.IsOverridden));

        // 2. Out-of-bounds integer rejected -> moderation.invalid_policy_value
        var outOfBounds = await service.UpdatePolicyAsync(
            adminId,
            "claims.max_active_per_recipient",
            new UpdatePlatformPolicyRequest("0", "Try zero"),
            CancellationToken.None);
        Assert.True(outOfBounds.IsFailure);
        Assert.Equal("moderation.invalid_policy_value", outOfBounds.Error.Code);

        // 3. Unknown policy key rejected -> moderation.unknown_policy_key
        var unknown = await service.UpdatePolicyAsync(
            adminId,
            "unknown.key",
            new UpdatePlatformPolicyRequest("123", "Test"),
            CancellationToken.None);
        Assert.True(unknown.IsFailure);
        Assert.Equal("moderation.unknown_policy_key", unknown.Error.Code);

        // 4. Valid update persists override and writes audit record
        var updated = await service.UpdatePolicyAsync(
            adminId,
            "claims.max_active_per_recipient",
            new UpdatePlatformPolicyRequest("15", "Seasonal surge"),
            CancellationToken.None);
        Assert.True(updated.IsSuccess);
        Assert.True(updated.Value.IsOverridden);
        Assert.Equal("15", updated.Value.Value);
        Assert.Equal("10", updated.Value.DefaultValue);

        var audit = await service.GetPolicyAuditAsync("claims.max_active_per_recipient", CancellationToken.None);
        Assert.True(audit.IsSuccess);
        Assert.Single(audit.Value);
        Assert.Equal("10", audit.Value[0].PreviousValue);
        Assert.Equal("15", audit.Value[0].NewValue);
        Assert.Equal(adminId, audit.Value[0].ActorAccountId);
    }
}
