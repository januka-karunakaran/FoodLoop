using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupHandoverCompletionAndRollbackTests
{
    private sealed class FakeClaimReader(AcceptedClaimForPickup claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<AcceptedClaimForPickup?>(claim);
    }

    private sealed class InMemoryPickupRepo(PickupCollection pickup) : IPickupRepository
    {
        public List<PickupAuditRecord> CommittedAudits { get; } = [];

        public Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.Id == pickupId ? pickup : null);

        public Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.ClaimId == claimId ? pickup : null);

        public Task<Result> CreateAsync(PickupCollection p, PickupAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
            CancellationToken cancellationToken)
        {
            var outcome = await action(pickup, cancellationToken);
            if (outcome.IsFailure)
            {
                // Simulates transaction rollback: audit is not committed.
                return Result.Failure<T>(outcome.Error);
            }

            CommittedAudits.Add(outcome.Value.Audit);
            return Result.Success(outcome.Value.Value);
        }

        public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
            CancellationToken cancellationToken)
        {
            var (outcome, audit) = await action(pickup, cancellationToken);
            if (audit is not null)
            {
                CommittedAudits.Add(audit);
            }

            return outcome;
        }
    }

    private sealed class StubCompletionCoordinator(Result result) : IPickupCompletionCoordinator
    {
        public decimal? ReconciledQuantity { get; private set; }

        public Task<Result> CompleteClaimAndReconcileInventoryAsync(
            Guid claimId,
            Guid offerId,
            Guid pickupId,
            decimal actualCollectedQuantity,
            Guid actorAccountId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken)
        {
            ReconciledQuantity = actualCollectedQuantity;
            return Task.FromResult(result);
        }
    }

    private sealed class StubTraceService : ISafetyTraceService
    {
        public Guid? LinkedCollectionId { get; private set; }

        public Task<Result<OfferTraceLinkDto>> RegisterOfferTraceAsync(Guid offerId, Guid donorOrganizationId, Guid actorAccountId, string? donorBatchReference, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<Result<OfferTraceLinkDto>> LinkClaimAsync(Guid offerId, Guid claimId, Guid actorAccountId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<Result<OfferTraceLinkDto>> LinkCollectionAsync(Guid offerId, Guid collectionId, Guid actorAccountId, CancellationToken cancellationToken)
        {
            LinkedCollectionId = collectionId;
            return Task.FromResult(Result.Success(new OfferTraceLinkDto(
                Guid.NewGuid(), "TRC-1", offerId, Guid.NewGuid(), null, null, collectionId,
                DateTimeOffset.UtcNow, null, DateTimeOffset.UtcNow, [])));
        }

        public Task<Result<OfferTraceLinkDto>> GetByOfferIdAsync(Guid offerId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task CompleteHandover_RequiresDualConfirmation_RollsBackOnFailure_AndLinksTraceOnSuccess()
    {
        var now = new DateTimeOffset(2026, 12, 24, 13, 0, 0, TimeSpan.Zero);
        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, claim.RecipientOrganizationId, 4m, "Loaf", now, now.AddHours(2), now);

        var repo = new InMemoryPickupRepo(pickup);
        var trace = new StubTraceService();

        // 1. Before dual confirmation -> pickup.dual_confirmation_required
        var failingCoord = new StubCompletionCoordinator(Result.Failure(new Error("claims.reconciliation_failed", "Simulated failure")));
        var failingService = new PickupService(new FakeClaimReader(claim), repo, TimeProvider.System, null, null, failingCoord, trace);

        Assert.True(pickup.ConfirmHandoverByDonor(now).IsSuccess);
        var missingRec = await failingService.CompleteHandoverAsync(Guid.NewGuid(), pickup.Id, CancellationToken.None);
        Assert.True(missingRec.IsFailure);
        Assert.Equal("pickup.dual_confirmation_required", missingRec.Error.Code);

        // 2. Both confirmed, coordinator fails -> rolled back, no audit committed, trace not linked
        Assert.True(pickup.ConfirmHandoverByRecipient(now).IsSuccess);
        Assert.True(pickup.RecordCollectedQuantity(3m, "One damaged", now).IsSuccess);

        var rolledBack = await failingService.CompleteHandoverAsync(Guid.NewGuid(), pickup.Id, CancellationToken.None);
        Assert.True(rolledBack.IsFailure);
        Assert.Equal("claims.reconciliation_failed", rolledBack.Error.Code);
        Assert.Empty(repo.CommittedAudits);
        Assert.Null(trace.LinkedCollectionId);

        // 3. Reset in-memory pickup to Arrived with confirmations & partial qty; succeed coordinator -> Completed + trace linked
        var pickup2 = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, claim.RecipientOrganizationId, 4m, "Loaf", now, now.AddHours(2), now);
        Assert.True(pickup2.ConfirmHandoverByDonor(now).IsSuccess);
        Assert.True(pickup2.ConfirmHandoverByRecipient(now).IsSuccess);
        Assert.True(pickup2.RecordCollectedQuantity(3m, "One damaged", now).IsSuccess);

        var repo2 = new InMemoryPickupRepo(pickup2);
        var okCoord = new StubCompletionCoordinator(Result.Success());
        var okService = new PickupService(new FakeClaimReader(claim), repo2, TimeProvider.System, null, null, okCoord, trace);

        var completed = await okService.CompleteHandoverAsync(Guid.NewGuid(), pickup2.Id, CancellationToken.None);
        Assert.True(completed.IsSuccess);
        Assert.Equal(PickupStatus.Completed, completed.Value.Status);
        Assert.Equal(3m, okCoord.ReconciledQuantity);
        Assert.Equal(pickup2.Id, trace.LinkedCollectionId);
        Assert.Single(repo2.CommittedAudits);
    }
}
