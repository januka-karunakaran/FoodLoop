using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferDiscoveryBoundsTests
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

    [Theory]
    [InlineData(6.9271, null, 5000.0, "discovery.incomplete_coordinates")]
    [InlineData(null, 79.8612, 5000.0, "discovery.incomplete_coordinates")]
    [InlineData(-91.0, 79.8612, 5000.0, "discovery.invalid_latitude")]
    [InlineData(6.9271, 181.0, 5000.0, "discovery.invalid_longitude")]
    [InlineData(6.9271, 79.8612, 499.0, "discovery.invalid_radius")]
    [InlineData(6.9271, 79.8612, 100_001.0, "discovery.invalid_radius")]
    public async Task DiscoverAsync_RejectsOutOfBoundsGeospatialInputs(
        double? lat,
        double? lon,
        double? radius,
        string expectedErrorCode)
    {
        var readSource = new StubReadSource();
        var service = CreateService(readSource);

        var result = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), lat, lon, radius),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(expectedErrorCode, result.Error.Code);
        Assert.Null(readSource.LastQuery);
    }

    [Fact]
    public async Task DiscoverAsync_PassesValidBoundedInputsToReadSource()
    {
        var readSource = new StubReadSource();
        var service = CreateService(readSource);

        var result = await service.DiscoverAsync(
            new DiscoverOffersRequest(Guid.NewGuid(), 6.9271, 79.8612, 5000),
            Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(readSource.LastQuery);
        Assert.Equal(6.9271, readSource.LastQuery!.Latitude);
        Assert.Equal(79.8612, readSource.LastQuery.Longitude);
        Assert.Equal(5000, readSource.LastQuery.RadiusMeters);
    }
}
