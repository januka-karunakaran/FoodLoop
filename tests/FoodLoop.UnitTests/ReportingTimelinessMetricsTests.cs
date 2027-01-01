using FoodLoop.Modules.Reporting.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingTimelinessMetricsTests
{
    [Fact]
    public void ComputeTimeToFirstClaim_ReturnsNulls_WhenNoOffersPublished()
    {
        var result = ReportingService.ComputeTimeToFirstClaim(
            new Dictionary<Guid, DateTimeOffset>(),
            new Dictionary<Guid, DateTimeOffset>());

        Assert.Equal(0, result.PublishedOfferCount);
        Assert.Equal(0, result.OffersWithClaimsCount);
        Assert.Equal(0, result.OffersWithoutClaimsCount);
        Assert.Null(result.AverageSeconds);
        Assert.Null(result.MedianSeconds);
        Assert.Null(result.MinSeconds);
        Assert.Null(result.MaxSeconds);
    }

    [Fact]
    public void ComputeTimeToFirstClaim_HandlesPartialClaims_AndComputesStats()
    {
        var baseTime = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var o1 = Guid.NewGuid();
        var o2 = Guid.NewGuid();
        var o3 = Guid.NewGuid(); // no claim

        var offers = new Dictionary<Guid, DateTimeOffset>
        {
            [o1] = baseTime,
            [o2] = baseTime,
            [o3] = baseTime
        };

        var claims = new Dictionary<Guid, DateTimeOffset>
        {
            [o1] = baseTime.AddSeconds(60),
            [o2] = baseTime.AddSeconds(180)
        };

        var result = ReportingService.ComputeTimeToFirstClaim(offers, claims);

        Assert.Equal(3, result.PublishedOfferCount);
        Assert.Equal(2, result.OffersWithClaimsCount);
        Assert.Equal(1, result.OffersWithoutClaimsCount);
        Assert.Equal(120d, result.AverageSeconds);
        Assert.Equal(120d, result.MedianSeconds);
        Assert.Equal(60d, result.MinSeconds);
        Assert.Equal(180d, result.MaxSeconds);
    }
}
