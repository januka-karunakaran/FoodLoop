using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferPostGisLocationTests
{
    [Fact]
    public void SetPickupWindowAndLocation_PopulatesWgs84PointWithLongitudeXAndLatitudeY()
    {
        var now = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Fresh Meals",
            "Surplus rice and curry",
            FoodCategory.PreparedMeals,
            MeasurementUnit.Portion,
            10m,
            now);

        offer.SetPickupWindowAndLocation(
            now.AddHours(1),
            now.AddHours(3),
            now.AddHours(4),
            "10 Main St",
            "Colombo",
            "Colombo 01",
            6.9271,
            79.8612,
            now);

        Assert.NotNull(offer.PickupLocation);
        Assert.Equal(4326, offer.PickupLocation!.SRID);
        Assert.Equal(79.8612, offer.PickupLocation.X, 6);
        Assert.Equal(6.9271, offer.PickupLocation.Y, 6);
    }
}
