using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupWindowSchedulingTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class FakeClaimReader(AcceptedClaimForPickup claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<AcceptedClaimForPickup?>(claim);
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
    public async Task SchedulingAndRescheduling_EnforceDeadlineAndWindowGuards()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var claimId = Guid.NewGuid();
        var claim = new AcceptedClaimForPickup(
            claimId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), true, "Accepted");

        var repo = new InMemoryPickupRepo();
        var service = new PickupService(new FakeClaimReader(claim), repo, clock);

        // 1. Window exceeding claim deadline -> pickup.invalid_window
        var overDeadline = await service.InitializePickupAsync(
            Guid.NewGuid(),
            new InitializePickupRequest(claimId, now.AddMinutes(10), now.AddHours(4)),
            CancellationToken.None);
        Assert.True(overDeadline.IsFailure);
        Assert.Equal("pickup.invalid_window", overDeadline.Error.Code);

        // 2. Valid initialization
        var created = await service.InitializePickupAsync(
            Guid.NewGuid(),
            new InitializePickupRequest(claimId, now.AddMinutes(15), now.AddHours(2)),
            CancellationToken.None);
        Assert.True(created.IsSuccess);
        var pickupId = created.Value.Id;

        // 3. Reschedule with past start -> pickup.invalid_window
        var pastStart = await service.ReschedulePickupWindowAsync(
            Guid.NewGuid(),
            pickupId,
            new ReschedulePickupWindowRequest(now.AddMinutes(-10), now.AddHours(2)),
            CancellationToken.None);
        Assert.True(pastStart.IsFailure);
        Assert.Equal("pickup.invalid_window", pastStart.Error.Code);

        // 4. Valid reschedule within claim deadline
        var rescheduled = await service.ReschedulePickupWindowAsync(
            Guid.NewGuid(),
            pickupId,
            new ReschedulePickupWindowRequest(now.AddMinutes(30), now.AddHours(2).AddMinutes(30)),
            CancellationToken.None);
        Assert.True(rescheduled.IsSuccess);
        Assert.Equal(now.AddMinutes(30), rescheduled.Value.ScheduledStartUtc);

        // 5. After claim deadline elapses -> pickup.claim_expired
        clock.CurrentUtcNow = now.AddHours(3);
        var expired = await service.ReschedulePickupWindowAsync(
            Guid.NewGuid(),
            pickupId,
            new ReschedulePickupWindowRequest(now.AddHours(3).AddMinutes(5), now.AddHours(3).AddMinutes(30)),
            CancellationToken.None);
        Assert.True(expired.IsFailure);
        Assert.Equal("pickup.claim_expired", expired.Error.Code);
    }
}
