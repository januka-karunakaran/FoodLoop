using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimIdempotencyTests
{
    private sealed class AllowGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class CountingReservationStore : IOfferInventoryReservationStore
    {
        public int AllocateCalls { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
        {
            AllocateCalls++;
            return Task.FromResult(Result.Success(new OfferReservationAllocationResult(
                offerId, Guid.NewGuid(), "Loaf", utcNow.AddHours(3), utcNow.AddHours(4), quantity, 10m - quantity)));
        }

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
    }

    private sealed class InMemoryClaimRepo : IClaimReservationRepository
    {
        public List<Claim> Stored { get; } = [];

        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => Task.FromResult(Stored.FirstOrDefault(c => c.RecipientOrganizationId == recipientOrganizationId && c.IdempotencyKey == idempotencyKey));

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim, InventoryReservation reservation, ClaimAuditRecord auditRecord, ClaimOutboxEvent outboxEvent, Func<Task<Result>>? postInsertCheck, CancellationToken cancellationToken)
        {
            Stored.Add(claim);
            return Task.FromResult(Result.Success());
        }
    }

    [Fact]
    public async Task CreateClaimAsync_ReplaysSamePayload_AndRejectsConflictingPayload()
    {
        var store = new CountingReservationStore();
        var repo = new InMemoryClaimRepo();
        var service = new ClaimService(new AllowGuard(), store, repo, Options.Create(new ClaimOptions()), TimeProvider.System);

        var offerId = Guid.NewGuid();
        var recId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var req = new CreateClaimRequest(offerId, recId, 3m, "Loaf");

        var first = await service.CreateClaimAsync(actorId, req, CancellationToken.None, "key-123");
        Assert.True(first.IsSuccess);
        Assert.False(first.Value.IsIdempotentReplay);
        Assert.Equal(1, store.AllocateCalls);

        // Replay with same key and same payload -> returns same Claim.Id without allocating again
        var replay = await service.CreateClaimAsync(actorId, req, CancellationToken.None, "  key-123  ");
        Assert.True(replay.IsSuccess);
        Assert.True(replay.Value.IsIdempotentReplay);
        Assert.Equal(first.Value.Id, replay.Value.Id);
        Assert.Equal(1, store.AllocateCalls);

        // Same key with different quantity -> 409 conflict
        var conflict = await service.CreateClaimAsync(actorId, req with { Quantity = 4m }, CancellationToken.None, "key-123");
        Assert.True(conflict.IsFailure);
        Assert.Equal("claims.idempotency_conflict", conflict.Error.Code);
        Assert.Equal(1, store.AllocateCalls);
    }

    [Fact]
    public void NormalizeKey_RejectsEmptyAndOversizedKeys()
    {
        Assert.Equal("claims.invalid_idempotency_key", ClaimIdempotencyFingerprint.NormalizeKey("   ").Error.Code);
        Assert.Equal("claims.invalid_idempotency_key", ClaimIdempotencyFingerprint.NormalizeKey(new string('a', 129)).Error.Code);
    }
}
