using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimAutoAcceptPolicyTests
{
    private sealed class AllowRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class StubReservationStore : IOfferInventoryReservationStore
    {
        public int ReleaseCalls { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
            => Task.FromResult(Result.Success(new OfferReservationAllocationResult(
                offerId, Guid.NewGuid(), "Loaf", utcNow.AddHours(3), utcNow.AddHours(4), quantity, 10m - quantity)));

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
        }
    }

    private sealed class CapturingRepo(bool failSave = false) : IClaimReservationRepository
    {
        public ClaimAuditRecord? LastAudit { get; private set; }
        public ClaimOutboxEvent? LastOutbox { get; private set; }

        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => Task.FromResult<Claim?>(null);

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim, InventoryReservation reservation, ClaimAuditRecord auditRecord, ClaimOutboxEvent outboxEvent, Func<Task<Result>>? postInsertCheck, CancellationToken cancellationToken)
        {
            if (failSave)
            {
                return Task.FromResult(Result.Failure(new Error("claims.save_failed", "Simulated persistence failure.")));
            }

            LastAudit = auditRecord;
            LastOutbox = outboxEvent;
            return Task.FromResult(Result.Success());
        }
    }

    [Fact]
    public async Task AutoAcceptPolicy_AcceptsWithinThreshold_DeniesAboveThreshold_AndCompensatesOnFailure()
    {
        var store = new StubReservationStore();
        var repo = new CapturingRepo();
        var opts = Options.Create(new ClaimOptions { AutoAcceptEnabled = true, AutoAcceptMaxQuantity = 5m });
        var service = new ClaimService(new AllowRecipientGuard(), store, repo, opts, TimeProvider.System);

        // Within threshold (<= 5) -> Accepted atomically with ClaimAutoAccepted audit + ClaimAccepted outbox
        var accepted = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf"),
            CancellationToken.None);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(ClaimStatus.Accepted, accepted.Value.Status);
        Assert.Equal("ClaimAutoAccepted", repo.LastAudit?.EventType);
        Assert.Equal("ClaimAccepted", repo.LastOutbox?.EventType);

        // Exceeds AutoAcceptMaxQuantity (> 5) -> remains Reserved (auto-accept denied)
        var reserved = await service.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 6m, "Loaf"),
            CancellationToken.None);
        Assert.True(reserved.IsSuccess);
        Assert.Equal(ClaimStatus.Reserved, reserved.Value.Status);
        Assert.Equal("ClaimReserved", repo.LastAudit?.EventType);

        // Persistence failure during auto-accept triggers compensating inventory release
        var failingService = new ClaimService(new AllowRecipientGuard(), store, new CapturingRepo(failSave: true), opts, TimeProvider.System);
        var failed = await failingService.CreateClaimAsync(
            Guid.NewGuid(),
            new CreateClaimRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf"),
            CancellationToken.None);
        Assert.True(failed.IsFailure);
        Assert.Equal(1, store.ReleaseCalls);
    }
}
