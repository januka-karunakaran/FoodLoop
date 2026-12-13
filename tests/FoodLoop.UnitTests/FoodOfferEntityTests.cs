using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class FoodOfferEntityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateDraft_WithDecimalPrecision_ShouldInitializeQuantitiesAndVersion()
    {
        var donorOrgId = Guid.NewGuid();
        var creatorId = Guid.NewGuid();

        var offer = FoodOffer.CreateDraft(
            donorOrgId,
            creatorId,
            "  Fresh Bread Loaves  ",
            "Baked this morning.",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Kilogram,
            12.375m,
            FixedNow);

        Assert.NotEqual(Guid.Empty, offer.Id);
        Assert.Equal("Fresh Bread Loaves", offer.Title);
        Assert.Equal(FoodOfferStatus.Draft, offer.Status);
        Assert.Equal(12.375m, offer.TotalQuantity);
        Assert.Equal(0m, offer.ReservedQuantity);
        Assert.Equal(0m, offer.CollectedQuantity);
        Assert.Equal(12.375m, offer.AvailableQuantity);
        Assert.Equal(1, offer.ConcurrencyVersion);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-0.001)]
    public void CreateDraft_WithNonPositiveQuantity_ShouldThrowArgumentOutOfRange(decimal invalidQty)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FoodOffer.CreateDraft(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Produce Box",
                "Fresh",
                FoodCategory.FreshProduce,
                MeasurementUnit.Kilogram,
                invalidQty,
                FixedNow));
    }

    [Fact]
    public void CreateDraft_WithExcessScaleOrIncompatibleUnit_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(() =>
            FoodOffer.CreateDraft(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Milk",
                "Fresh",
                FoodCategory.DairyAndChilled,
                MeasurementUnit.Liter,
                1.2345m,
                FixedNow));

        Assert.Throws<InvalidOperationException>(() =>
            FoodOffer.CreateDraft(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Rice Meals",
                "Hot",
                FoodCategory.PreparedMeals,
                MeasurementUnit.Liter,
                5m,
                FixedNow));
    }

    [Fact]
    public void AllocateReleaseAndCollect_ShouldPreserveExactDecimals_AndRejectOverallocation()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Soup Batch",
            "Vegetable soup",
            FoodCategory.DairyAndChilled,
            MeasurementUnit.Liter,
            10.500m,
            FixedNow);

        offer.AllocateReservation(4.250m, FixedNow.AddMinutes(1));
        Assert.Equal(4.250m, offer.ReservedQuantity);
        Assert.Equal(6.250m, offer.AvailableQuantity);

        Assert.Throws<InvalidOperationException>(() =>
            offer.AllocateReservation(6.251m, FixedNow.AddMinutes(2)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            offer.AllocateReservation(0m, FixedNow.AddMinutes(2)));

        offer.MarkCollected(2.000m, FixedNow.AddMinutes(3));
        Assert.Equal(2.250m, offer.ReservedQuantity);
        Assert.Equal(2.000m, offer.CollectedQuantity);
        Assert.Equal(6.250m, offer.AvailableQuantity);

        offer.ReleaseReservation(1.250m, FixedNow.AddMinutes(4));
        Assert.Equal(1.000m, offer.ReservedQuantity);
        Assert.Equal(7.500m, offer.AvailableQuantity);

        Assert.Throws<InvalidOperationException>(() =>
            offer.ReleaseReservation(1.001m, FixedNow.AddMinutes(5)));
    }
}
