using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ClaimPrivatePickupDetailsTests
{
    private sealed class FakeRepo(IReadOnlyList<Claim> claims) : IClaimQueryRepository
    {
        public Task<Claim?> FindByIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult(claims.FirstOrDefault(c => c.Id == claimId));

        public Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByRecipientOrganizationAsync(
            Guid recipientOrganizationId, ClaimStatus? status, int page, int pageSize, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByDonorOrganizationAsync(
            Guid donorOrganizationId, Guid? offerId, ClaimStatus? status, int page, int pageSize, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class ScopedRecipientGuard(Guid allowedOrgId, Guid allowedActorId) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(recipientOrganizationId == allowedOrgId && actorAccountId == allowedActorId
                ? new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)
                : new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
    }

    private sealed class DenyDonorGuard : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));
    }

    private sealed class FakePickupReader : IOfferPrivatePickupReader
    {
        public Task<OfferPrivatePickupDetails?> GetPrivatePickupDetailsAsync(Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult<OfferPrivatePickupDetails?>(new OfferPrivatePickupDetails(
                offerId,
                "42 Secret Kitchen Lane",
                "Colombo",
                "Colombo",
                6.9271,
                79.8612,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddHours(3),
                "Ring side bell"));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task PrivatePickupDetails_AllowedOnlyForAcceptedActiveClaim_DeniedForReservedRevokedOrExpired()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var recOrgId = Guid.NewGuid();
        var recActorId = Guid.NewGuid();

        var reservedClaim = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), recOrgId, recActorId, 2m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);

        var acceptedClaim = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), recOrgId, recActorId, 2m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var acceptedRes = InventoryReservation.CreateActive(acceptedClaim.Id, acceptedClaim.OfferId, 2m, "Loaf", now.AddHours(1), now);
        Assert.True(acceptedClaim.Accept(acceptedRes, Guid.NewGuid(), now).IsSuccess);

        var rejectedClaim = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), recOrgId, recActorId, 2m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var rejectedRes = InventoryReservation.CreateActive(rejectedClaim.Id, rejectedClaim.OfferId, 2m, "Loaf", now.AddHours(1), now);
        Assert.True(rejectedClaim.Reject(rejectedRes, "No stock", Guid.NewGuid(), now).IsSuccess);

        var repo = new FakeRepo([reservedClaim, acceptedClaim, rejectedClaim]);
        var service = new ClaimQueryService(
            repo,
            new ScopedRecipientGuard(recOrgId, recActorId),
            new DenyDonorGuard(),
            new FakePickupReader(),
            new FixedTimeProvider(now));

        // 1. Reserved (not yet accepted) -> denied
        var reservedResult = await service.GetPrivatePickupDetailsAsync(recActorId, reservedClaim.Id, false, CancellationToken.None);
        Assert.True(reservedResult.IsFailure);
        Assert.Equal("claims.pickup_details_not_authorized", reservedResult.Error.Code);

        // 2. Accepted -> allowed with exact private address
        var acceptedResult = await service.GetPrivatePickupDetailsAsync(recActorId, acceptedClaim.Id, false, CancellationToken.None);
        Assert.True(acceptedResult.IsSuccess);
        Assert.Equal("42 Secret Kitchen Lane", acceptedResult.Value.PickupAddress);

        // 3. Rejected / revoked -> denied
        var rejectedResult = await service.GetPrivatePickupDetailsAsync(recActorId, rejectedClaim.Id, false, CancellationToken.None);
        Assert.True(rejectedResult.IsFailure);
        Assert.Equal("claims.pickup_details_not_authorized", rejectedResult.Error.Code);

        // 4. Past PickupDeadlineUtc -> expired denial
        var expiredService = new ClaimQueryService(
            repo,
            new ScopedRecipientGuard(recOrgId, recActorId),
            new DenyDonorGuard(),
            new FakePickupReader(),
            new FixedTimeProvider(now.AddHours(4)));
        var expiredResult = await expiredService.GetPrivatePickupDetailsAsync(recActorId, acceptedClaim.Id, false, CancellationToken.None);
        Assert.True(expiredResult.IsFailure);
        Assert.Equal("claims.pickup_details_expired", expiredResult.Error.Code);
    }
}
