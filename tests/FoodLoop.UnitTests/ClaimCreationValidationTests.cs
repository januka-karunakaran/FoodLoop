using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimCreationValidationTests
{
    private sealed class StubGuard(RecipientDiscoveryAccessStatus status) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(status, status == RecipientDiscoveryAccessStatus.Allowed ? null : "Denied"));
    }

    private sealed class StubReservationStore(decimal available) : IOfferInventoryReservationStore
    {
        public int ReleaseCalls { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
        {
            if (quantity > available)
            {
                return Task.FromResult(Result.Failure<OfferReservationAllocationResult>(
                    new Error("claims.insufficient_inventory", "Insufficient inventory.")));
            }

            return Task.FromResult(Result.Success(new OfferReservationAllocationResult(
                offerId,
                Guid.NewGuid(),
                "Loaf",
                utcNow.AddHours(3),
                utcNow.AddHours(4),
                quantity,
                available - quantity)));
        }

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, available)));
        }
    }

    private sealed class StubClaimRepo : IClaimReservationRepository
    {
        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => Task.FromResult<Claim?>(null);

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim, InventoryReservation reservation, ClaimAuditRecord auditRecord, ClaimOutboxEvent outboxEvent, Func<Task<Result>>? postInsertCheck, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }

    [Fact]
    public async Task CreateClaimAsync_RejectsCapacityExceeded_UnverifiedRecipient_AndInsufficientInventory()
    {
        var store = new StubReservationStore(available: 5m);
        var service = new ClaimService(
            new StubGuard(RecipientDiscoveryAccessStatus.Allowed),
            store,
            new StubClaimRepo(),
            Options.Create(new ClaimOptions()),
            TimeProvider.System);

        // Exceeds recipient capacity
        var capResult = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 8m, "Loaf", RecipientCapacityUnits: 5m),
            CancellationToken.None);
        Assert.Equal("claims.exceeds_recipient_capacity", capResult.Error.Code);

        // Insufficient inventory
        var invResult = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 6m, "Loaf"),
            CancellationToken.None);
        Assert.Equal("claims.insufficient_inventory", invResult.Error.Code);

        // Unverified recipient
        var unverifiedService = new ClaimService(
            new StubGuard(RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended),
            store,
            new StubClaimRepo(),
            Options.Create(new ClaimOptions()),
            TimeProvider.System);
        var authResult = await unverifiedService.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf"),
            CancellationToken.None);
        Assert.Equal("claims.recipient_not_verified_or_suspended", authResult.Error.Code);
    }

    [Fact]
    public async Task CreateClaimAsync_CompensatesReservation_WhenDeadlineExceedsPickupWindow()
    {
        var store = new StubReservationStore(available: 10m);
        var service = new ClaimService(
            new StubGuard(RecipientDiscoveryAccessStatus.Allowed),
            store,
            new StubClaimRepo(),
            Options.Create(new ClaimOptions()),
            TimeProvider.System);

        var result = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf", RequestedPickupDeadlineUtc: DateTimeOffset.UtcNow.AddHours(10)),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("claims.invalid_pickup_deadline", result.Error.Code);
        Assert.Equal(1, store.ReleaseCalls);
    }
}
