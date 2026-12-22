using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferDiscoveryFilterTests
{
    private sealed class AllowRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class StubReadSource : IOfferDiscoveryReadSource
    {
        public OfferDiscoveryQuery? LastQuery { get; private set; }

        public Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
            OfferDiscoveryQuery query,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken)
        {
            LastQuery = query;
            return Task.FromResult<IReadOnlyList<OfferDiscoveryCandidate>>([]);
        }

        public Task<OfferDiscoveryCandidate?> GetPublicCandidateByIdAsync(
            Guid offerId,
            double? originLatitude,
            double? originLongitude,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) => Task.FromResult<OfferDiscoveryCandidate?>(null);
    }

    private static OfferDiscoveryService CreateService(StubReadSource readSource)
    {
        var options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        var db = new DiscoveryDbContext(options);
        return new OfferDiscoveryService(new AllowRecipientGuard(), readSource, db, TimeProvider.System);
    }

    [Fact]
    public async Task DiscoverAsync_RequiresExplicitUnitWhenQuantityFilterProvided()
    {
        var readSource = new StubReadSource();
        var service = CreateService(readSource);

        var result = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, MinAvailableQuantity: 5m),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("discovery.unit_required_for_quantity_filter", result.Error.Code);
    }

    [Fact]
    public async Task DiscoverAsync_RejectsInvalidQuantityRange()
    {
        var readSource = new StubReadSource();
        var service = CreateService(readSource);

        var zeroMin = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Unit: "Loaf", MinAvailableQuantity: 0m),
            Guid.NewGuid(),
            CancellationToken.None);
        Assert.Equal("discovery.invalid_quantity_range", zeroMin.Error.Code);

        var inverted = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Unit: "Loaf", MinAvailableQuantity: 10m, MaxAvailableQuantity: 5m),
            Guid.NewGuid(),
            CancellationToken.None);
        Assert.Equal("discovery.invalid_quantity_range", inverted.Error.Code);
    }

    [Fact]
    public async Task DiscoverAsync_ForwardsCombinedCategoryUnitAndQuantityFilters()
    {
        var readSource = new StubReadSource();
        var service = CreateService(readSource);

        var result = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, "BakeryAndPastry", "Loaf", 5m, 20m),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(readSource.LastQuery);
        Assert.Equal("BakeryAndPastry", readSource.LastQuery!.Category);
        Assert.Equal("Loaf", readSource.LastQuery.Unit);
        Assert.Equal(5m, readSource.LastQuery.MinAvailableQuantity);
        Assert.Equal(20m, readSource.LastQuery.MaxAvailableQuantity);
    }
}
