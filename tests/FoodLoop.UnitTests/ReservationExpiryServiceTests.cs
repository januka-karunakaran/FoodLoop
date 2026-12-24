using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReservationExpiryServiceTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeExpiryRepo(Claim claim) : IReservationExpiryRepository
    {
        public Task<IReadOnlyList<Guid>> FindExpiredClaimIdsAsync(DateTimeOffset utcNow, int batchSize, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>(
                (claim.Status is ClaimStatus.Reserved or ClaimStatus.Accepted)
                && ClaimDeadlinePolicy.IsReservationExpired(claim.HoldExpiresAtUtc, claim.PickupDeadlineUtc, utcNow)
                    ? [claim.Id]
                    : []);
    }

    private sealed class FakeDecisionRepo(Claim claim, InventoryReservation reservation) : IClaimDecisionRepository
    {
        public async Task<Result<T>> ExecuteDecisionAsync<T>(
            Guid claimId,
            Func<Claim, InventoryReservation, CancellationToken, Task<Result<(T Value, ClaimAuditRecord Audit, ClaimOutboxEvent Outbox, Func<Task<Result>>? AfterSave)>>> action,
            CancellationToken cancellationToken)
        {
            var outcome = await action(claim, reservation, cancellationToken);
            if (outcome.IsFailure)
            {
                return Result.Failure<T>(outcome.Error);
            }

            if (outcome.Value.AfterSave is not null)
            {
                var after = await outcome.Value.AfterSave();
                if (after.IsFailure)
                {
                    return Result.Failure<T>(after.Error);
                }
            }

            return Result.Success(outcome.Value.Value);
        }
    }

    private sealed class TrackingReleaseStore : IOfferInventoryReservationStore
    {
        public int ReleaseCalls { get; private set; }
        public decimal ReleasedQuantity { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
            => throw new NotSupportedException();

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            ReleasedQuantity += quantity;
            return Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
        }
    }

    [Fact]
    public async Task ProcessExpiredReservations_ExpiresElapsedClaimOnce_AndIgnoresRepeatedRun()
    {
        var createdAt = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var claim = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", createdAt.AddHours(3), createdAt.AddHours(1), null, null, createdAt);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 4m, "Loaf", createdAt.AddHours(1), createdAt);
        var store = new TrackingReleaseStore();

        // At exact expiry boundary (createdAt + 1h) -> expires once and releases 4m
        var service = new ReservationExpiryService(
            new FakeExpiryRepo(claim),
            new FakeDecisionRepo(claim, reservation),
            store,
            new FixedTimeProvider(createdAt.AddHours(1)));

        var firstRun = await service.ProcessExpiredReservationsAsync(CancellationToken.None);
        Assert.Equal(1, firstRun);
        Assert.Equal(ClaimStatus.Expired, claim.Status);
        Assert.Equal(ReservationStatus.Expired, reservation.Status);
        Assert.Equal(1, store.ReleaseCalls);
        Assert.Equal(4m, store.ReleasedQuantity);

        // Repeated run -> 0 expired, no duplicate release
        var secondRun = await service.ProcessExpiredReservationsAsync(CancellationToken.None);
        Assert.Equal(0, secondRun);
        Assert.Equal(1, store.ReleaseCalls);
        Assert.Equal(4m, store.ReleasedQuantity);
    }
}
