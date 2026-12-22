using FoodLoop.Modules.Discovery.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class OfferVisibilityPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static OfferDiscoveryCandidate CreateCandidate(
        string status = "Published",
        decimal availableQuantity = 5m,
        DateTimeOffset? expiresAtUtc = null,
        DateTimeOffset? pickupEndUtc = null,
        DateTimeOffset? bestBeforeUtc = null,
        bool attested = true)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Fresh Loaves",
            "Surplus bread",
            "BakeryAndPastry",
            "Loaf",
            status,
            availableQuantity,
            Now.AddMinutes(-15),
            pickupEndUtc ?? Now.AddHours(3),
            expiresAtUtc ?? Now.AddHours(4),
            "Colombo",
            "Colombo 01",
            6.9271,
            79.8612,
            "Ambient",
            "Contains wheat",
            Now.AddHours(-1),
            bestBeforeUtc ?? Now.AddHours(6),
            attested,
            null);

    [Theory]
    [InlineData("Published", true)]
    [InlineData("PartiallyReserved", true)]
    [InlineData("Draft", false)]
    [InlineData("FullyReserved", false)]
    [InlineData("Completed", false)]
    [InlineData("Expired", false)]
    [InlineData("Cancelled", false)]
    [InlineData("RemovedByModeration", false)]
    public void IsVisible_AllowsOnlyActivePublishedOrPartiallyReserved(string status, bool expected)
    {
        var candidate = CreateCandidate(status: status);
        Assert.Equal(expected, OfferVisibilityPolicy.IsVisible(candidate, Now));
    }

    [Fact]
    public void IsVisible_ExcludesZeroQuantityExpiredAndUnattested()
    {
        Assert.False(OfferVisibilityPolicy.IsVisible(CreateCandidate(availableQuantity: 0m), Now));
        Assert.False(OfferVisibilityPolicy.IsVisible(CreateCandidate(expiresAtUtc: Now.AddMinutes(-1)), Now));
        Assert.False(OfferVisibilityPolicy.IsVisible(CreateCandidate(pickupEndUtc: Now.AddMinutes(-1)), Now));
        Assert.False(OfferVisibilityPolicy.IsVisible(CreateCandidate(bestBeforeUtc: Now.AddMinutes(-1)), Now));
        Assert.False(OfferVisibilityPolicy.IsVisible(CreateCandidate(attested: false), Now));
    }
}
