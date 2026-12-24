using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimDeadlinePolicyTests
{
    private sealed class DeterministicTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class AllowGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class FixedOfferStore(DateTimeOffset pickupWindowEndUtc, DateTimeOffset offerExpiresAtUtc) : IOfferInventoryReservationStore
    {
        public int ReleaseCalls { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
        {
            if (ClaimDeadlinePolicy.IsOfferExpired(offerExpiresAtUtc, pickupWindowEndUtc, utcNow))
            {
                return Task.FromResult(Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.offer_expired", "Offer has expired.")));
            }

            return Task.FromResult(Result.Success(new OfferReservationAllocationResult(
                offerId, Guid.NewGuid(), "Loaf", pickupWindowEndUtc, offerExpiresAtUtc, quantity, 10m - quantity)));
        }

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
        }
    }

    private sealed class NoopRepo : IClaimReservationRepository
    {
        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => Task.FromResult<Claim?>(null);

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim, InventoryReservation reservation, ClaimAuditRecord auditRecord, ClaimOutboxEvent outboxEvent, Func<Task<Result>>? postInsertCheck, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }

    [Fact]
    public void DeadlineBoundaries_EvaluateDeterministicallyAtExactTicks()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var offerExpiry = now.AddHours(2);
        var windowEnd = now.AddHours(3);

        // Offer expiry boundary: 1 tick before is active, exact match is expired
        Assert.False(ClaimDeadlinePolicy.IsOfferExpired(offerExpiry, windowEnd, offerExpiry.AddTicks(-1)));
        Assert.True(ClaimDeadlinePolicy.IsOfferExpired(offerExpiry, windowEnd, offerExpiry));
        Assert.True(ClaimDeadlinePolicy.IsOfferExpired(offerExpiry.AddHours(5), windowEnd, windowEnd));

        // Lead time boundary: exactly minLeadTime (5 min) is rejected; +1 tick is accepted
        Assert.True(ClaimDeadlinePolicy.ValidatePickupDeadline(now.AddMinutes(5), windowEnd, 5, now).IsFailure);
        Assert.True(ClaimDeadlinePolicy.ValidatePickupDeadline(now.AddMinutes(5).AddTicks(1), windowEnd, 5, now).IsSuccess);

        // Window end boundary: exact windowEnd is allowed; +1 tick is rejected
        Assert.True(ClaimDeadlinePolicy.ValidatePickupDeadline(windowEnd, windowEnd, 5, now).IsSuccess);
        Assert.True(ClaimDeadlinePolicy.ValidatePickupDeadline(windowEnd.AddTicks(1), windowEnd, 5, now).IsFailure);

        // Hold expiry clamps to pickupDeadlineUtc
        var shortDeadline = now.AddMinutes(20);
        Assert.Equal(shortDeadline, ClaimDeadlinePolicy.ComputeHoldExpiry(shortDeadline, 60, now));
        Assert.Equal(now.AddMinutes(60), ClaimDeadlinePolicy.ComputeHoldExpiry(windowEnd, 60, now));

        // Reservation expiry boundary: 1 tick before is active, exact match is expired
        var hold = now.AddMinutes(30);
        Assert.False(ClaimDeadlinePolicy.IsReservationExpired(hold, windowEnd, hold.AddTicks(-1)));
        Assert.True(ClaimDeadlinePolicy.IsReservationExpired(hold, windowEnd, hold));
    }

    [Fact]
    public async Task ClaimService_UsesInjectedTimeProvider_AtExactDeadlineBoundaries()
    {
        var baseNow = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var clock = new DeterministicTimeProvider(baseNow);
        var windowEnd = baseNow.AddMinutes(30);
        var store = new FixedOfferStore(windowEnd, baseNow.AddHours(2));

        var service = new ClaimService(
            new AllowGuard(),
            store,
            new NoopRepo(),
            Options.Create(new ClaimOptions { DefaultHoldMinutes = 60, MinLeadTimeBeforePickupEndMinutes = 5 }),
            clock);

        // At 10:00 with windowEnd 10:30 -> succeeds with HoldExpiresAtUtc clamped to 10:30
        var ok = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf"),
            CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Equal(windowEnd, ok.Value.HoldExpiresAtUtc);

        // Advance clock to 10:25:00 (exact 5-minute lead-time boundary) -> fails & releases reservation
        clock.CurrentUtcNow = windowEnd.AddMinutes(-5);
        var boundaryFail = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf"),
            CancellationToken.None);
        Assert.True(boundaryFail.IsFailure);
        Assert.Equal("claims.invalid_pickup_deadline", boundaryFail.Error.Code);
        Assert.Equal(1, store.ReleaseCalls);
    }
}
