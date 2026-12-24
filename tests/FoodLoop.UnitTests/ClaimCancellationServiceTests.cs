using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ClaimCancellationServiceTests
{
    private sealed class InMemoryDecisionRepo(Claim claim, InventoryReservation reservation) : IClaimDecisionRepository
    {
        public ClaimAuditRecord? LastAudit { get; private set; }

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

            LastAudit = outcome.Value.Audit;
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

    private sealed class ScopedRecipientGuard(Guid allowedOrgId, Guid allowedActorId) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(recipientOrganizationId == allowedOrgId && actorAccountId == allowedActorId
                ? new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)
                : new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
    }

    private sealed class ScopedDonorGuard(Guid allowedOrgId, Guid allowedActorId) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(donorOrganizationId == allowedOrgId && actorAccountId == allowedActorId
                ? new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)
                : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
    }

    private sealed class TrackingReleaseStore : IOfferInventoryReservationStore
    {
        public decimal ReleasedQuantity { get; private set; }
        public int ReleaseCalls { get; private set; }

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
    public async Task CancelClaim_ReleasesInventoryOnce_RejectsRepeatCancellation_AndBlocksUnrelatedParty()
    {
        var now = DateTimeOffset.UtcNow;
        var donorOrgId = Guid.NewGuid();
        var donorActorId = Guid.NewGuid();
        var recOrgId = Guid.NewGuid();
        var recActorId = Guid.NewGuid();
        var unrelatedActorId = Guid.NewGuid();

        var claim = Claim.CreateReserved(Guid.NewGuid(), donorOrgId, recOrgId, recActorId, 4m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 4m, "Loaf", now.AddHours(1), now);
        var repo = new InMemoryDecisionRepo(claim, reservation);
        var store = new TrackingReleaseStore();

        var service = new ClaimDecisionService(
            repo,
            new ScopedDonorGuard(donorOrgId, donorActorId),
            store,
            TimeProvider.System,
            null,
            new ScopedRecipientGuard(recOrgId, recActorId));

        // 1. Unrelated actor -> 403 forbidden
        var unauth = await service.CancelClaimAsync(unrelatedActorId, claim.Id, "Not mine", CancellationToken.None);
        Assert.True(unauth.IsFailure);
        Assert.Equal("claims.forbidden", unauth.Error.Code);
        Assert.Equal(0, store.ReleaseCalls);

        // 2. Recipient cancels with reason -> CancelledByRecipient & releases 4m
        var cancelled = await service.CancelClaimAsync(recActorId, claim.Id, "Van broke down", CancellationToken.None);
        Assert.True(cancelled.IsSuccess);
        Assert.Equal(ClaimStatus.CancelledByRecipient, claim.Status);
        Assert.Equal("Van broke down", claim.CancellationReason);
        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Equal(1, store.ReleaseCalls);
        Assert.Equal(4m, store.ReleasedQuantity);
        Assert.Equal("ClaimCancelledByRecipient", repo.LastAudit?.EventType);

        // 3. Repeat cancellation -> 409 invalid_transition, no second inventory release
        var repeat = await service.CancelClaimAsync(donorActorId, claim.Id, "Duplicate cancel", CancellationToken.None);
        Assert.True(repeat.IsFailure);
        Assert.Equal("claims.invalid_transition", repeat.Error.Code);
        Assert.Equal(1, store.ReleaseCalls);
        Assert.Equal(4m, store.ReleasedQuantity);
    }
}
