using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupCollectedQuantityValidationTests
{
    private sealed class FakeClaimReader(AcceptedClaimForPickup claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<AcceptedClaimForPickup?>(claim);
    }

    private sealed class InMemoryPickupRepo(PickupCollection pickup) : IPickupRepository
    {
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
            return outcome.IsFailure ? Result.Failure<T>(outcome.Error) : Result.Success(outcome.Value.Value);
        }

        public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
            CancellationToken cancellationToken)
        {
            var (outcome, _) = await action(pickup, cancellationToken);
            return outcome;
        }
    }

    [Fact]
    public async Task RecordCollectedQuantity_DeniesOverCollection_AndRequiresPartialReason()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, claim.RecipientOrganizationId, 4m, "Loaf", now, now.AddHours(2), now);
        var service = new PickupService(new FakeClaimReader(claim), new InMemoryPickupRepo(pickup), TimeProvider.System);

        // 1. Over-collection -> pickup.over_collection
        var over = await service.RecordCollectedQuantityAsync(Guid.NewGuid(), pickup.Id, new RecordCollectedQuantityRequest(5m), CancellationToken.None);
        Assert.True(over.IsFailure);
        Assert.Equal("pickup.over_collection", over.Error.Code);

        // 2. Partial without reason -> pickup.partial_reason_required
        var noReason = await service.RecordCollectedQuantityAsync(Guid.NewGuid(), pickup.Id, new RecordCollectedQuantityRequest(2.5m), CancellationToken.None);
        Assert.True(noReason.IsFailure);
        Assert.Equal("pickup.partial_reason_required", noReason.Error.Code);

        // 3. Partial with over-long reason -> pickup.invalid_reason
        var tooLong = await service.RecordCollectedQuantityAsync(
            Guid.NewGuid(),
            pickup.Id,
            new RecordCollectedQuantityRequest(2.5m, new string('x', PickupCollection.MaxReasonLength + 1)),
            CancellationToken.None);
        Assert.True(tooLong.IsFailure);
        Assert.Equal("pickup.invalid_reason", tooLong.Error.Code);

        // 4. Partial with valid reason -> succeeds
        var partialOk = await service.RecordCollectedQuantityAsync(
            Guid.NewGuid(),
            pickup.Id,
            new RecordCollectedQuantityRequest(2.5m, "  Two loaves damaged  "),
            CancellationToken.None);
        Assert.True(partialOk.IsSuccess);
        Assert.Equal(2.5m, partialOk.Value.ActualCollectedQuantity);
        Assert.Equal("Two loaves damaged", partialOk.Value.PartialCollectionReason);

        // 5. Full collection -> succeeds and clears partial reason
        var fullOk = await service.RecordCollectedQuantityAsync(
            Guid.NewGuid(),
            pickup.Id,
            new RecordCollectedQuantityRequest(4m),
            CancellationToken.None);
        Assert.True(fullOk.IsSuccess);
        Assert.Equal(4m, fullOk.Value.ActualCollectedQuantity);
        Assert.Null(fullOk.Value.PartialCollectionReason);
    }
}
