using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupDualHandoverConfirmationTests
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

    private sealed class DonorGuard(Guid orgId, Guid memberId) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(donorOrganizationId == orgId && actorAccountId == memberId
                ? new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)
                : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
    }

    private sealed class RecipientGuard(Guid orgId, Guid memberId) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(recipientOrganizationId == orgId && actorAccountId == memberId
                ? new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)
                : new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
    }

    [Fact]
    public async Task DualPartyConfirmation_EnforcesOrganizationAuthorization_AndReplayProtection()
    {
        var now = new DateTimeOffset(2026, 12, 24, 11, 0, 0, TimeSpan.Zero);
        var donorOrgId = Guid.NewGuid();
        var recOrgId = Guid.NewGuid();
        var donorUser = Guid.NewGuid();
        var recUser = Guid.NewGuid();
        var outsider = Guid.NewGuid();

        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), donorOrgId, recOrgId, 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, donorOrgId, recOrgId, 4m, "Loaf", now, now.AddHours(2), now);

        var service = new PickupService(
            new FakeClaimReader(claim),
            new InMemoryPickupRepo(pickup),
            TimeProvider.System,
            new RecipientGuard(recOrgId, recUser),
            new DonorGuard(donorOrgId, donorUser));

        // 1. Unauthorized callers denied
        Assert.Equal("pickup.forbidden", (await service.ConfirmDonorHandoverAsync(recUser, pickup.Id, CancellationToken.None)).Error.Code);
        Assert.Equal("pickup.forbidden", (await service.ConfirmRecipientHandoverAsync(donorUser, pickup.Id, CancellationToken.None)).Error.Code);
        Assert.Equal("pickup.forbidden", (await service.ConfirmDonorHandoverAsync(outsider, pickup.Id, CancellationToken.None)).Error.Code);

        // 2. Donor confirms once -> success; duplicate -> pickup.already_confirmed
        var donorOk = await service.ConfirmDonorHandoverAsync(donorUser, pickup.Id, CancellationToken.None);
        Assert.True(donorOk.IsSuccess);
        Assert.NotNull(donorOk.Value.DonorConfirmedAtUtc);
        Assert.Null(donorOk.Value.RecipientConfirmedAtUtc);

        var donorReplay = await service.ConfirmDonorHandoverAsync(donorUser, pickup.Id, CancellationToken.None);
        Assert.True(donorReplay.IsFailure);
        Assert.Equal("pickup.already_confirmed", donorReplay.Error.Code);

        // 3. Recipient confirms once -> success; duplicate -> pickup.already_confirmed
        var recOk = await service.ConfirmRecipientHandoverAsync(recUser, pickup.Id, CancellationToken.None);
        Assert.True(recOk.IsSuccess);
        Assert.NotNull(recOk.Value.DonorConfirmedAtUtc);
        Assert.NotNull(recOk.Value.RecipientConfirmedAtUtc);

        var recReplay = await service.ConfirmRecipientHandoverAsync(recUser, pickup.Id, CancellationToken.None);
        Assert.True(recReplay.IsFailure);
        Assert.Equal("pickup.already_confirmed", recReplay.Error.Code);
    }
}
