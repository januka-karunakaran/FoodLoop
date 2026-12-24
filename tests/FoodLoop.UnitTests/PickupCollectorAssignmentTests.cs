using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupCollectorAssignmentTests
{
    private sealed class FakeClaimReader(AcceptedClaimForPickup claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<AcceptedClaimForPickup?>(claim);
    }

    private sealed class InMemoryPickupRepo(PickupCollection pickup) : IPickupRepository
    {
        public Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.Id == pickupId ? pickup : null);

        public Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.ClaimId == claimId ? pickup : null);

        public Task<Result> CreateAsync(PickupCollection p, PickupAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
            CancellationToken cancellationToken)
        {
            var outcome = await action(pickup, cancellationToken);
            return outcome.IsFailure ? Result.Failure<T>(outcome.Error) : Result.Success(outcome.Value.Value);
        }

        public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
            CancellationToken cancellationToken)
        {
            var (outcome, _) = await action(pickup, cancellationToken);
            return outcome;
        }
    }

    private sealed class MembershipGuard(Guid orgId, HashSet<Guid> activeMembers) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(recipientOrganizationId == orgId && activeMembers.Contains(actorAccountId)
                ? new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)
                : new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
    }

    [Fact]
    public async Task AssignCollector_AllowsActiveMember_DeniesUnrelatedOrRevokedCollector()
    {
        var now = DateTimeOffset.UtcNow;
        var recOrgId = Guid.NewGuid();
        var adminMember = Guid.NewGuid();
        var activeCollector = Guid.NewGuid();
        var revokedCollector = Guid.NewGuid();
        var unrelatedUser = Guid.NewGuid();

        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), recOrgId, 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, recOrgId, 4m, "Loaf", now, now.AddHours(2), now);

        var members = new HashSet<Guid> { adminMember, activeCollector };
        var service = new PickupService(
            new FakeClaimReader(claim),
            new InMemoryPickupRepo(pickup),
            TimeProvider.System,
            new MembershipGuard(recOrgId, members));

        // 1. Unrelated or revoked collector -> pickup.invalid_collector
        var denied = await service.AssignCollectorAsync(adminMember, pickup.Id, new AssignCollectorRequest(revokedCollector), CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal("pickup.invalid_collector", denied.Error.Code);
        Assert.Equal(PickupStatus.Scheduled, pickup.Status);

        // 2. Non-member caller -> pickup.forbidden
        var unauth = await service.AssignCollectorAsync(unrelatedUser, pickup.Id, new AssignCollectorRequest(activeCollector), CancellationToken.None);
        Assert.True(unauth.IsFailure);
        Assert.Equal("pickup.forbidden", unauth.Error.Code);

        // 3. Active member -> CollectorAssigned
        var ok = await service.AssignCollectorAsync(adminMember, pickup.Id, new AssignCollectorRequest(activeCollector), CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Equal(PickupStatus.CollectorAssigned, ok.Value.Status);
        Assert.Equal(activeCollector, ok.Value.AssignedCollectorAccountId);
    }
}
