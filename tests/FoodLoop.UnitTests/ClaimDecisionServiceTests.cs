using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ClaimDecisionServiceTests
{
    private sealed class InMemoryDecisionRepo(Claim claim, InventoryReservation reservation) : IClaimDecisionRepository
    {
        public ClaimAuditRecord? LastAudit { get; private set; }
        public ClaimOutboxEvent? LastOutbox { get; private set; }

        public async Task<Result<T>> ExecuteDecisionAsync<T>(
            Guid claimId,
            Func<Claim, InventoryReservation, CancellationToken, Task<Result<(T Value, ClaimAuditRecord Audit, ClaimOutboxEvent Outbox, Func<Task<Result>>? AfterSave)>>> action,
            CancellationToken cancellationToken)
        {
            if (claimId != claim.Id)
            {
                return Result.Failure<T>(new Error("claims.not_found", "Claim was not found."));
            }

            var outcome = await action(claim, reservation, cancellationToken);
            if (outcome.IsFailure)
            {
                return Result.Failure<T>(outcome.Error);
            }

            LastAudit = outcome.Value.Audit;
            LastOutbox = outcome.Value.Outbox;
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

    private sealed class ScopedDonorGuard(Guid allowedDonorOrgId, Guid allowedActorId) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(donorOrganizationId == allowedDonorOrgId && actorAccountId == allowedActorId
                ? new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)
                : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
    }

    private sealed class RecordingReleaseStore : IOfferInventoryReservationStore
    {
        public decimal ReleasedQuantity { get; private set; }

        public Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
            Guid offerId, decimal quantity, string? expectedUnitCode, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken, int? expectedConcurrencyVersion = null)
            => throw new NotSupportedException();

        public Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
            Guid offerId, decimal quantity, Guid actorAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            ReleasedQuantity += quantity;
            return Task.FromResult(Result.Success(new OfferReservationReleaseResult(offerId, quantity, 10m)));
        }
    }

    [Fact]
    public async Task ApproveAndReject_EnforceDonorOwnership_AndValidStateTransitions()
    {
        var now = DateTimeOffset.UtcNow;
        var donorOrgId = Guid.NewGuid();
        var donorActorId = Guid.NewGuid();
        var unrelatedActorId = Guid.NewGuid();

        var claim = Claim.CreateReserved(Guid.NewGuid(), donorOrgId, Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 4m, "Loaf", now.AddHours(1), now);
        var repo = new InMemoryDecisionRepo(claim, reservation);
        var releaseStore = new RecordingReleaseStore();
        var service = new ClaimDecisionService(repo, new ScopedDonorGuard(donorOrgId, donorActorId), releaseStore, TimeProvider.System);

        // Unrelated actor cannot approve or reject
        var unauthApprove = await service.ApproveClaimAsync(unrelatedActorId, claim.Id, CancellationToken.None);
        Assert.True(unauthApprove.IsFailure);
        Assert.Equal("claims.forbidden", unauthApprove.Error.Code);
        Assert.Equal(ClaimStatus.Reserved, claim.Status);

        // Owning donor approves -> Accepted
        var approve = await service.ApproveClaimAsync(donorActorId, claim.Id, CancellationToken.None);
        Assert.True(approve.IsSuccess);
        Assert.Equal(ClaimStatus.Accepted, claim.Status);
        Assert.NotNull(claim.AcceptedAtUtc);
        Assert.Equal("ClaimAccepted", repo.LastAudit?.EventType);
        Assert.Equal("ClaimAccepted", repo.LastOutbox?.EventType);

        // Cannot reject after Accepted
        var rejectAfterAccept = await service.RejectClaimAsync(donorActorId, claim.Id, "Too late", CancellationToken.None);
        Assert.True(rejectAfterAccept.IsFailure);
        Assert.Equal("claims.invalid_transition", rejectAfterAccept.Error.Code);
        Assert.Equal(0m, releaseStore.ReleasedQuantity);

        // Fresh claim rejected by donor -> Rejected & releases reservation
        var claim2 = Claim.CreateReserved(Guid.NewGuid(), donorOrgId, Guid.NewGuid(), Guid.NewGuid(), 3m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var res2 = InventoryReservation.CreateActive(claim2.Id, claim2.OfferId, 3m, "Loaf", now.AddHours(1), now);
        var repo2 = new InMemoryDecisionRepo(claim2, res2);
        var service2 = new ClaimDecisionService(repo2, new ScopedDonorGuard(donorOrgId, donorActorId), releaseStore, TimeProvider.System);

        var reject = await service2.RejectClaimAsync(donorActorId, claim2.Id, "Kitchen closed early", CancellationToken.None);
        Assert.True(reject.IsSuccess);
        Assert.Equal(ClaimStatus.Rejected, claim2.Status);
        Assert.Equal("Kitchen closed early", claim2.RejectionReason);
        Assert.Equal(ReservationStatus.Released, res2.Status);
        Assert.Equal(3m, releaseStore.ReleasedQuantity);

        // Cannot approve after Rejected
        var approveAfterReject = await service2.ApproveClaimAsync(donorActorId, claim2.Id, CancellationToken.None);
        Assert.True(approveAfterReject.IsFailure);
        Assert.Equal("claims.invalid_transition", approveAfterReject.Error.Code);
    }
}
