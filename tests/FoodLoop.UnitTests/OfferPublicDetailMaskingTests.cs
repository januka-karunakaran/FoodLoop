using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class OfferPublicDetailMaskingTests
{
    private sealed class StubGuard : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed));
    }

    private sealed class StubReadSource(OfferDiscoveryCandidate? candidate) : IOfferDiscoveryReadSource
    {
        public Task<IReadOnlyList<OfferDiscoveryCandidate>> QueryDiscoverableCandidatesAsync(
            OfferDiscoveryQuery query,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<OfferDiscoveryCandidate>>([]);

        public Task<OfferDiscoveryCandidate?> GetPublicCandidateByIdAsync(
            Guid offerId,
            double? originLatitude,
            double? originLongitude,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken) => Task.FromResult(candidate);
    }

    [Fact]
    public async Task GetPublicDetailAsync_MasksExactCoordinatesAndNeverExposesPrivateAddressOrContact()
    {
        var now = DateTimeOffset.UtcNow;
        var offerId = Guid.NewGuid();
        var candidate = new OfferDiscoveryCandidate(
            offerId,
            Guid.NewGuid(),
            "Masked Bakery Offer",
            "Fresh bread",
            "BakeryAndPastry",
            "Loaf",
            "Published",
            8m,
            now.AddMinutes(30),
            now.AddHours(3),
            now.AddHours(4),
            "Colombo",
            "Colombo 01",
            6.92719,
            79.86129,
            "Ambient",
            "Contains wheat",
            now.AddHours(-1),
            now.AddHours(6),
            true,
            1550);

        var options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        var service = new OfferDiscoveryService(new StubGuard(), new StubReadSource(candidate), new DiscoveryDbContext(options), TimeProvider.System);

        var result = await service.GetPublicDetailAsync(offerId, 6.92, 79.86, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal(6.93, result.Value.ApproximateLatitude);
        Assert.Equal(79.86, result.Value.ApproximateLongitude);
        Assert.True(result.Value.PrivateAddressAndContactMasked);
        Assert.False(result.Value.PlatformCertifiesFoodSafety);

        var propNames = typeof(PublicOfferDetailProjection).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("PickupAddress", propNames);
        Assert.DoesNotContain("CreatedByAccountId", propNames);
        Assert.DoesNotContain("ContactPhone", propNames);
        Assert.DoesNotContain("ContactEmail", propNames);
    }

    [Fact]
    public async Task GetPublicDetailAsync_ReturnsNotFoundForMissingOrDraftOffer()
    {
        var options = new DbContextOptionsBuilder<DiscoveryDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseNetTopologySuite())
            .Options;
        var service = new OfferDiscoveryService(new StubGuard(), new StubReadSource(null), new DiscoveryDbContext(options), TimeProvider.System);

        var result = await service.GetPublicDetailAsync(Guid.NewGuid(), null, null, CancellationToken.None);
        Assert.True(result.IsFailure);
        Assert.Equal("discovery.offer_not_found", result.Error.Code);
    }
}
