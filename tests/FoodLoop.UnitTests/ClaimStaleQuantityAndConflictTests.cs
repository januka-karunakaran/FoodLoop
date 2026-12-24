using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimStaleQuantityAndConflictTests
{
    private sealed class AllowRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(
            Guid recipientOrganizationId,
            Guid actorAccountId,
            CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class FakeRepo : IClaimReservationRepository
    {
        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => Task.FromResult<Claim?>(null);

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim,
            InventoryReservation reservation,
            ClaimAuditRecord auditRecord,
            ClaimOutboxEvent outboxEvent,
            Func<Task<Result>>? postInsertCheck,
            CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }

    private sealed class RetryingReservationStore : IOfferInventoryReservationStore
    {
        private int _attempt;

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId,
            decimal quantity,
            string? expectedUnitCode,
            Guid actorAccountId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken,
            int? expectedConcurrencyVersion = null)
        {
            _attempt++;
            if (_attempt == 1)
            {
                return Task.FromResult(Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.concurrent_conflict", "Another claim updated this offer concurrently.")));
            }

            if (expectedConcurrencyVersion == 1)
            {
                return Task.FromResult(Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.stale_offer_quantity", "Offer quantity or state changed since it was last read.")));
            }

            return Task.FromResult(Result.Success(new OfferReservationAllocationResult(
                offerId,
                Guid.NewGuid(),
                "Loaf",
                utcNow.AddHours(3),
                utcNow.AddHours(4),
                quantity,
                10m - quantity)));
        }

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId,
            decimal quantity,
            Guid actorAccountId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken)
            => Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
    }

    [Fact]
    public async Task CreateClaimAsync_ReturnsSafeConflictErrors_AndSucceedsOnRetryWithLatestVersion()
    {
        var store = new RetryingReservationStore();
        var service = new ClaimService(
            new AllowRecipientGuard(),
            store,
            new FakeRepo(),
            Options.Create(new ClaimOptions()),
            TimeProvider.System);

        var offerId = Guid.NewGuid();
        var recId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        // Attempt 1: transient concurrent conflict -> safe domain error
        var conflict = await service.CreateClaimAsync(
            actorId,
            new CreateClaimRequest(offerId, recId, 2m, "Loaf", ExpectedConcurrencyVersion: 1),
            CancellationToken.None);
        Assert.True(conflict.IsFailure);
        Assert.Equal("claims.concurrent_conflict", conflict.Error.Code);

        // Attempt 2: stale concurrency version -> safe domain error
        var stale = await service.CreateClaimAsync(
            actorId,
            new CreateClaimRequest(offerId, recId, 2m, "Loaf", ExpectedConcurrencyVersion: 1),
            CancellationToken.None);
        Assert.True(stale.IsFailure);
        Assert.Equal("claims.stale_offer_quantity", stale.Error.Code);

        // Attempt 3: retry with refreshed concurrency version -> succeeds cleanly
        var retry = await service.CreateClaimAsync(
            actorId,
            new CreateClaimRequest(offerId, recId, 2m, "Loaf", ExpectedConcurrencyVersion: 2),
            CancellationToken.None);
        Assert.True(retry.IsSuccess);
        Assert.Equal(2m, retry.Value.ClaimedQuantity);
    }
}
