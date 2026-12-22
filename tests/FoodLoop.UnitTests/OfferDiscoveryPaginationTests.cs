using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferDiscoveryPaginationTests
{
    private sealed class AllowRecipientGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class StaticReadSource(IReadOnlyList<OfferDiscoveryCandidate> items) : IOfferDiscoveryReadSource
    {
        public Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
            OfferDiscoveryQuery query,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) => Task.FromResult(items);

        public Task<OfferDiscoveryCandidate?> GetPublicCandidateByIdAsync(
            Guid offerId,
            double? originLatitude,
            double? originLongitude,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) => Task.FromResult<OfferDiscoveryCandidate?>(null);
    }

    private static OfferDiscoveryCandidate MakeItem(Guid id, DateTimeOffset expiresAt, decimal qty, double? distance)
        => new(
            id,
            Guid.NewGuid(),
            "Offer",
            "Desc",
            "BakeryAndPastry",
            "Loaf",
            "Published",
            qty,
            expiresAt.AddHours(-3),
            expiresAt.AddHours(-1),
            expiresAt,
            "Colombo",
            "Colombo 01",
            6.9271,
            79.8612,
            "Ambient",
            "Contains wheat",
            expiresAt.AddHours(-4),
            expiresAt.AddHours(2),
            true,
            distance);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task DiscoverAsync_RejectsInvalidPaginationBounds(int page, int pageSize)
    {
        var options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        var service = new OfferDiscoveryService(new AllowRecipientGuard(), new StaticReadSource([]), new DiscoveryDbContext(options), TimeProvider.System);

        var result = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Page: page, PageSize: pageSize),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("discovery.invalid_pagination", result.Error.Code);
    }

    [Fact]
    public async Task DiscoverAsync_PaginatesDeterministicallyAcrossPageBoundaries()
    {
        var now = DateTimeOffset.UtcNow;
        var sameExpiry = now.AddHours(4);
        var id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var id3 = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var id4 = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var id5 = Guid.Parse("00000000-0000-0000-0000-000000000005");

        var items = new[]
        {
            MakeItem(id5, sameExpiry, 5m, 1000),
            MakeItem(id2, sameExpiry, 10m, 1000),
            MakeItem(id4, sameExpiry, 8m, 1000),
            MakeItem(id1, sameExpiry, 2m, 1000),
            MakeItem(id3, sameExpiry, 12m, 1000)
        };

        var options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        var service = new OfferDiscoveryService(new AllowRecipientGuard(), new StaticReadSource(items), new DiscoveryDbContext(options), TimeProvider.System);

        var p1 = (await service.DiscoverAsync(new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Page: 1, PageSize: 2), Guid.NewGuid(), CancellationToken.None)).Value;
        var p2 = (await service.DiscoverAsync(new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Page: 2, PageSize: 2), Guid.NewGuid(), CancellationToken.None)).Value;
        var p3 = (await service.DiscoverAsync(new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Page: 3, PageSize: 2), Guid.NewGuid(), CancellationToken.None)).Value;
        var p4 = (await service.DiscoverAsync(new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000, Page: 4, PageSize: 2), Guid.NewGuid(), CancellationToken.None)).Value;

        Assert.Equal(5, p1.TotalCount);
        Assert.Equal(3, p1.TotalPages);
        Assert.False(p1.HasPreviousPage);
        Assert.True(p1.HasNextPage);
        Assert.Equal([id1, id2], p1.Items.Select(x => x.OfferId).ToArray());

        Assert.True(p2.HasPreviousPage);
        Assert.True(p2.HasNextPage);
        Assert.Equal([id3, id4], p2.Items.Select(x => x.OfferId).ToArray());

        Assert.True(p3.HasPreviousPage);
        Assert.False(p3.HasNextPage);
        Assert.Equal([id5], p3.Items.Select(x => x.OfferId).ToArray());

        Assert.Empty(p4.Items);
    }
}
