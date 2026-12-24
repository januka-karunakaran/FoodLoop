using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ClaimPartialApprovalTests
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

    private sealed class AllowDonorGuard : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed));
    }

    private sealed class TrackingReleaseStore : IOfferInventoryReservationStore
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
    public async Task PartialApproval_ReleasesExcessWhenAllowed_AndBlocksWhenDisabled()
    {
        var now = DateTimeOffset.UtcNow;
        var claim = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 7m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var reservation = InventoryReservation.CreateActive(claim.Id, claim.OfferId, 7m, "Loaf", now.AddHours(1), now);
        var repo = new InMemoryDecisionRepo(claim, reservation);
        var releaseStore = new TrackingReleaseStore();

        // Disabled by policy -> 409 claims.partial_approval_disabled
        var disabledService = new ClaimDecisionService(
            repo,
            new AllowDonorGuard(),
            releaseStore,
            TimeProvider.System,
            Options.Create(new ClaimOptions { AllowPartialApproval = false }));

        var disabled = await disabledService.ApproveClaimAsync(Guid.NewGuid(), claim.Id, CancellationToken.None, 4m);
        Assert.True(disabled.IsFailure);
        Assert.Equal("claims.partial_approval_disabled", disabled.Error.Code);
        Assert.Equal(ClaimStatus.Reserved, claim.Status);
        Assert.Equal(0m, releaseStore.ReleasedQuantity);

        // Enabled -> approves 4m and releases excess 3m
        var enabledService = new ClaimDecisionService(
            repo,
            new AllowDonorGuard(),
            releaseStore,
            TimeProvider.System,
            Options.Create(new ClaimOptions { AllowPartialApproval = true }));

        var approved = await enabledService.ApproveClaimAsync(Guid.NewGuid(), claim.Id, CancellationToken.None, 4m);
        Assert.True(approved.IsSuccess);
        Assert.Equal(ClaimStatus.Accepted, approved.Value.Status);
        Assert.Equal(4m, approved.Value.ClaimedQuantity);
        Assert.Equal(4m, reservation.ReservedQuantity);
        Assert.Equal(3m, releaseStore.ReleasedQuantity);
        Assert.Equal("ClaimPartiallyAccepted", repo.LastAudit?.EventType);
    }
}
