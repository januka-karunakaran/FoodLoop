using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferDetailAndPaginationTests
{
    private sealed class AllowGuard : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 51)]
    public async Task ListByDonorOrganizationAsync_WithInvalidPagination_ShouldReturnFailure(int page, int pageSize)
    {
        var options = new DbContextOptionsBuilder<OffersDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        await using var db = new OffersDbContext(options);
        var service = new OfferService(db, new AllowGuard(), new BlockingDefaultOfferSafetyPolicy(), new DefaultOfferListingRestrictionPolicy(), new OfferAuditLogger(db, TimeProvider.System), TimeProvider.System);

        var result = await service.ListByDonorOrganizationAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            page,
            pageSize,
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("offers.invalid_pagination", result.Error.Code);
    }

    [Fact]
    public void DonorOfferListItem_ShouldProjectLightweightSummaryFields()
    {
        var now = DateTimeOffset.UtcNow;
        var item = new DonorOfferListItem(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Produce Box",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            FoodOfferStatus.Draft,
            10m,
            2m,
            8m,
            now.AddHours(1),
            now.AddHours(3),
            now.AddHours(4),
            now);

        Assert.Equal(8m, item.AvailableQuantity);
        Assert.Equal("Produce Box", item.Title);
    }
}
