using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupStateMachineTests
{
    private sealed class FakeClaimReader(AcceptedClaimForPickup? claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult(claim);
    }

    private sealed class InMemoryPickupRepo : IPickupRepository
    {
        public PickupCollection? Stored { get; private set; }

        public Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken)
            => Task.FromResult(Stored?.Id == pickupId ? Stored : null);

        public Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult(Stored?.ClaimId == claimId ? Stored : null);

        public Task<Result> CreateAsync(PickupCollection pickup, PickupAuditRecord auditRecord, CancellationToken cancellationToken)
        {
            Stored = pickup;
            return Task.FromResult(Result.Success());
        }

        public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
            CancellationToken cancellationToken)
        {
            if (Stored is null || Stored.Id != pickupId)
            {
                return Result.Failure<T>(new Error("pickup.not_found", "Pickup was not found."));
            }

            var outcome = await action(Stored, cancellationToken);
            return outcome.IsFailure ? Result.Failure<T>(outcome.Error) : Result.Success(outcome.Value.Value);
        }

        public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
            CancellationToken cancellationToken)
        {
            if (Stored is null || Stored.Id != pickupId)
            {
                return Result.Failure<T>(new Error("pickup.not_found", "Pickup was not found."));
            }

            var (outcome, _) = await action(Stored, cancellationToken);
            return outcome;
        }
    }

    [Fact]
    public void PickupLifecycleStateMachine_EnforcesValidTransitionsAndTerminalStates()
    {
        Assert.True(PickupLifecycleStateMachine.CanTransition(PickupStatus.Scheduled, PickupStatus.CollectorAssigned));
        Assert.True(PickupLifecycleStateMachine.CanTransition(PickupStatus.CollectorAssigned, PickupStatus.EnRoute));
        Assert.True(PickupLifecycleStateMachine.CanTransition(PickupStatus.EnRoute, PickupStatus.Arrived));
        Assert.True(PickupLifecycleStateMachine.CanTransition(PickupStatus.Arrived, PickupStatus.Completed));

        Assert.False(PickupLifecycleStateMachine.CanTransition(PickupStatus.Completed, PickupStatus.Cancelled));
        Assert.False(PickupLifecycleStateMachine.CanTransition(PickupStatus.Cancelled, PickupStatus.Completed));
        Assert.False(PickupLifecycleStateMachine.CanTransition(PickupStatus.Expired, PickupStatus.Scheduled));
        Assert.False(PickupLifecycleStateMachine.CanTransition(PickupStatus.Arrived, PickupStatus.Scheduled));
    }

    [Fact]
    public async Task InitializePickup_RejectsUnacceptedClaim_AndPersistsAcceptedClaim()
    {
        var now = DateTimeOffset.UtcNow;
        var claimId = Guid.NewGuid();

        var unacceptedClaim = new AcceptedClaimForPickup(
            claimId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), false, "Reserved");

        var repo = new InMemoryPickupRepo();
        var deniedService = new PickupService(new FakeClaimReader(unacceptedClaim), repo, TimeProvider.System);
        var denied = await deniedService.InitializePickupAsync(Guid.NewGuid(), new InitializePickupRequest(claimId), CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal("pickup.claim_not_accepted", denied.Error.Code);
        Assert.Null(repo.Stored);

        var acceptedClaim = unacceptedClaim with { IsAccepted = true, CurrentStatus = "Accepted" };
        var okService = new PickupService(new FakeClaimReader(acceptedClaim), repo, TimeProvider.System);
        var ok = await okService.InitializePickupAsync(Guid.NewGuid(), new InitializePickupRequest(claimId), CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Equal(PickupStatus.Scheduled, ok.Value.Status);
        Assert.Equal(claimId, ok.Value.ClaimId);
    }
}
