using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ClaimQueryServiceTests
{
    private sealed class FakeClaimQueryRepository(IReadOnlyList<Claim> claims) : IClaimQueryRepository
    {
        public Task<Claim?> FindByIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult(claims.FirstOrDefault(c => c.Id == claimId));

        public Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByRecipientOrganizationAsync(
            Guid recipientOrganizationId,
            ClaimStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            var filtered = claims
                .Where(c => c.RecipientOrganizationId == recipientOrganizationId)
                .Where(c => !status.HasValue || c.Status == status.Value)
                .OrderByDescending(c => c.CreatedAtUtc)
                .ToList();

            var paged = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return Task.FromResult<(IReadOnlyList<Claim>, int)>((paged, filtered.Count));
        }

        public Task<(IReadOnlyList<Claim> Items, int TotalCount)> ListByDonorOrganizationAsync(
            Guid donorOrganizationId,
            Guid? offerId,
            ClaimStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            var filtered = claims
                .Where(c => c.DonorOrganizationId == donorOrganizationId)
                .Where(c => !offerId.HasValue || c.OfferId == offerId.Value)
                .Where(c => !status.HasValue || c.Status == status.Value)
                .OrderByDescending(c => c.CreatedAtUtc)
                .ToList();

            var paged = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return Task.FromResult<(IReadOnlyList<Claim>, int)>((paged, filtered.Count));
        }
    }

    private sealed class ScopedRecipientGuard(Guid allowedOrgId, Guid allowedActorId) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(
            Guid recipientOrganizationId,
            Guid actorAccountId,
            CancellationToken cancellationToken)
        {
            if (recipientOrganizationId == allowedOrgId && actorAccountId == allowedActorId)
            {
                return Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
            }

            return Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
        }
    }

    private sealed class ScopedDonorGuard(Guid allowedOrgId, Guid allowedActorId) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(
            Guid donorOrganizationId,
            Guid actorAccountId,
            CancellationToken cancellationToken)
        {
            if (donorOrganizationId == allowedOrgId && actorAccountId == allowedActorId)
            {
                return Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed));
            }

            return Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));
        }

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(
            Guid donorOrganizationId,
            Guid actorAccountId,
            CancellationToken cancellationToken)
            => CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
    }

    [Fact]
    public async Task ScopedListingAndDetail_AllowsOwningRecipientAndDonor_AndBlocksUnrelatedOrganization()
    {
        var now = DateTimeOffset.UtcNow;
        var donorOrgA = Guid.NewGuid();
        var donorActorA = Guid.NewGuid();
        var recOrgA = Guid.NewGuid();
        var recActorA = Guid.NewGuid();
        var unrelatedActor = Guid.NewGuid();

        var claim1 = Claim.CreateReserved(Guid.NewGuid(), donorOrgA, recOrgA, recActorA, 3m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);
        var claim2 = Claim.CreateReserved(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "Loaf", now.AddHours(3), now.AddHours(1), null, null, now);

        var service = new ClaimQueryService(
            new FakeClaimQueryRepository([claim1, claim2]),
            new ScopedRecipientGuard(recOrgA, recActorA),
            new ScopedDonorGuard(donorOrgA, donorActorA));

        // Owning recipient sees only claim1
        var recList = await service.ListRecipientClaimsAsync(recActorA, recOrgA, null, 0, 500, CancellationToken.None);
        Assert.True(recList.IsSuccess);
        Assert.Single(recList.Value.Items);
        Assert.Equal(claim1.Id, recList.Value.Items[0].Id);
        Assert.Equal(1, recList.Value.Page);
        Assert.Equal(ClaimQueryService.MaxPageSize, recList.Value.PageSize);

        // Owning donor sees only claim1
        var donorList = await service.ListDonorClaimsAsync(donorActorA, donorOrgA, null, null, 1, 20, CancellationToken.None);
        Assert.True(donorList.IsSuccess);
        Assert.Single(donorList.Value.Items);
        Assert.Equal(claim1.Id, donorList.Value.Items[0].Id);

        // Owning recipient and donor can fetch detail
        Assert.True((await service.GetClaimByIdAsync(recActorA, claim1.Id, false, CancellationToken.None)).IsSuccess);
        Assert.True((await service.GetClaimByIdAsync(donorActorA, claim1.Id, false, CancellationToken.None)).IsSuccess);

        // Unrelated actor is forbidden from listing or viewing detail
        var forbiddenRecList = await service.ListRecipientClaimsAsync(unrelatedActor, recOrgA, null, 1, 20, CancellationToken.None);
        Assert.True(forbiddenRecList.IsFailure);
        Assert.Equal("claims.forbidden", forbiddenRecList.Error.Code);

        var forbiddenDonorList = await service.ListDonorClaimsAsync(unrelatedActor, donorOrgA, null, null, 1, 20, CancellationToken.None);
        Assert.True(forbiddenDonorList.IsFailure);
        Assert.Equal("claims.forbidden", forbiddenDonorList.Error.Code);

        var forbiddenDetail = await service.GetClaimByIdAsync(unrelatedActor, claim1.Id, false, CancellationToken.None);
        Assert.True(forbiddenDetail.IsFailure);
        Assert.Equal("claims.forbidden", forbiddenDetail.Error.Code);

        // Administrator can inspect claim detail
        var adminDetail = await service.GetClaimByIdAsync(unrelatedActor, claim1.Id, true, CancellationToken.None);
        Assert.True(adminDetail.IsSuccess);
        Assert.Equal(claim1.Id, adminDetail.Value.Id);
    }
}
