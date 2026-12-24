using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupTransitTransitionsTests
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

    [Fact]
    public async Task EnRouteAndArrived_EnforceAssignedCollectorAndOrdering()
    {
        var now = DateTimeOffset.UtcNow;
        var collectorId = Guid.NewGuid();
        var otherActor = Guid.NewGuid();
        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, claim.RecipientOrganizationId, 4m, "Loaf", now, now.AddHours(2), now);
        var service = new PickupService(new FakeClaimReader(claim), new InMemoryPickupRepo(pickup), TimeProvider.System);

        // 1. Cannot mark EnRoute before collector is assigned -> pickup.forbidden
        var beforeAssign = await service.MarkEnRouteAsync(collectorId, pickup.Id, CancellationToken.None);
        Assert.True(beforeAssign.IsFailure);
        Assert.Equal("pickup.forbidden", beforeAssign.Error.Code);

        Assert.True(pickup.AssignCollector(collectorId, now).IsSuccess);

        // 2. Non-assigned actor cannot mark EnRoute -> pickup.forbidden
        var wrongActor = await service.MarkEnRouteAsync(otherActor, pickup.Id, CancellationToken.None);
        Assert.True(wrongActor.IsFailure);
        Assert.Equal("pickup.forbidden", wrongActor.Error.Code);

        // 3. Cannot mark Arrived before EnRoute -> pickup.invalid_transition
        var outOfOrder = await service.MarkArrivedAsync(collectorId, pickup.Id, CancellationToken.None);
        Assert.True(outOfOrder.IsFailure);
        Assert.Equal("pickup.invalid_transition", outOfOrder.Error.Code);

        // 4. Valid sequence: CollectorAssigned -> EnRoute -> Arrived
        var enRoute = await service.MarkEnRouteAsync(collectorId, pickup.Id, CancellationToken.None);
        Assert.True(enRoute.IsSuccess);
        Assert.Equal(PickupStatus.EnRoute, enRoute.Value.Status);

        var arrived = await service.MarkArrivedAsync(collectorId, pickup.Id, CancellationToken.None);
        Assert.True(arrived.IsSuccess);
        Assert.Equal(PickupStatus.Arrived, arrived.Value.Status);

        // 5. Repeat EnRoute after Arrived -> pickup.invalid_transition
        var repeatEnRoute = await service.MarkEnRouteAsync(collectorId, pickup.Id, CancellationToken.None);
        Assert.True(repeatEnRoute.IsFailure);
        Assert.Equal("pickup.invalid_transition", repeatEnRoute.Error.Code);
    }
}
