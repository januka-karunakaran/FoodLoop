using FoodLoop.Api.Endpoints;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferPickupWindowAndLocationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    private static FoodOffer CreateDraft() =>
        FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Dinner Surplus",
            "Prepared rice packets",
            FoodCategory.PreparedMeals,
            MeasurementUnit.Portion,
            25m,
            FixedNow);

    [Fact]
    public void SetPickupWindowAndLocation_WithValidBoundaryAndCoordinates_ShouldSucceed()
    {
        var offer = CreateDraft();
        var start = FixedNow.AddHours(1);
        var end = FixedNow.AddHours(3);

        // expiresAt == pickupWindowEndUtc is valid boundary
        offer.SetPickupWindowAndLocation(
            start,
            end,
            end,
            "  42 Galle Road  ",
            "  Colombo  ",
            "  Colombo  ",
            6.9271,
            79.8612,
            FixedNow);

        Assert.True(offer.HasValidPickupLocationAndWindow);
        Assert.Equal("42 Galle Road", offer.PickupAddress);
        Assert.Equal(6.9271, offer.PickupLatitude);
        Assert.Equal(79.8612, offer.PickupLongitude);
    }

    [Fact]
    public void SetPickupWindowAndLocation_WithInvalidDeadlines_ShouldThrowArgumentException()
    {
        var offer = CreateDraft();
        var start = FixedNow.AddHours(2);
        var end = FixedNow.AddHours(4);

        // end == start
        Assert.Throws<ArgumentException>(() =>
            offer.SetPickupWindowAndLocation(start, start, end, "Addr", "City", "District", 6.9, 79.8, FixedNow));

        // end in the past
        Assert.Throws<ArgumentException>(() =>
            offer.SetPickupWindowAndLocation(FixedNow.AddHours(-2), FixedNow.AddMinutes(-1), end, "Addr", "City", "District", 6.9, 79.8, FixedNow));

        // expiresAt earlier than pickupWindowEnd
        Assert.Throws<ArgumentException>(() =>
            offer.SetPickupWindowAndLocation(start, end, end.AddMinutes(-1), "Addr", "City", "District", 6.9, 79.8, FixedNow));
    }

    [Theory]
    [InlineData(-90.0001, 79.8)]
    [InlineData(90.0001, 79.8)]
    [InlineData(6.9, -180.0001)]
    [InlineData(6.9, 180.0001)]
    [InlineData(double.NaN, 79.8)]
    [InlineData(6.9, double.PositiveInfinity)]
    public void SetPickupWindowAndLocation_WithInvalidCoordinates_ShouldThrowArgumentOutOfRange(double lat, double lng)
    {
        var offer = CreateDraft();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            offer.SetPickupWindowAndLocation(
                FixedNow.AddHours(1),
                FixedNow.AddHours(3),
                FixedNow.AddHours(4),
                "Addr",
                "City",
                "District",
                lat,
                lng,
                FixedNow));
    }

    [Fact]
    public void UpdateOfferPickupRequestValidator_ShouldRejectInvalidAndAcceptValid()
    {
        var validator = new UpdateOfferPickupRequestValidator();
        var start = FixedNow.AddHours(1);
        var end = FixedNow.AddHours(3);

        Assert.True(validator.Validate(new UpdateOfferPickupRequest(
            start, end, end, "42 Rd", "Colombo", "Colombo", -90d, 180d)).IsValid);

        Assert.False(validator.Validate(new UpdateOfferPickupRequest(
            start, start, end, "42 Rd", "Colombo", "Colombo", 6.9, 79.8)).IsValid);

        Assert.False(validator.Validate(new UpdateOfferPickupRequest(
            start, end, end.AddMinutes(-5), "42 Rd", "Colombo", "Colombo", 6.9, 79.8)).IsValid);

        Assert.False(validator.Validate(new UpdateOfferPickupRequest(
            start, end, end, "42 Rd", "Colombo", "Colombo", 91d, 79.8)).IsValid);
    }
}
