using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferQuantityAdjustmentAndCancelTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AdjustTotalQuantity_ShouldEnforceReservedAndCollectedConstraints()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Produce Boxes",
            "Assorted greens",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            10m,
            FixedNow);

        offer.Publish(FixedNow.AddMinutes(1));
        offer.AllocateReservation(6m, FixedNow.AddMinutes(2));
        offer.MarkCollected(2m, FixedNow.AddMinutes(3));
        // Now Reserved = 4, Collected = 2, Allocated = 6, Available = 4
        Assert.Equal(FoodOfferStatus.PartiallyReserved, offer.Status);

        // Reducing below allocated (6) must fail
        Assert.Throws<InvalidOperationException>(() =>
            offer.AdjustTotalQuantity(5.999m, FixedNow.AddMinutes(4)));

        // Reducing to exact allocated (6) transitions PartiallyReserved -> FullyReserved
        offer.AdjustTotalQuantity(6m, FixedNow.AddMinutes(5));
        Assert.Equal(FoodOfferStatus.FullyReserved, offer.Status);
        Assert.Equal(0m, offer.AvailableQuantity);

        // Increasing above allocated transitions FullyReserved -> PartiallyReserved
        offer.AdjustTotalQuantity(8m, FixedNow.AddMinutes(6));
        Assert.Equal(FoodOfferStatus.PartiallyReserved, offer.Status);
        Assert.Equal(2m, offer.AvailableQuantity);
    }

    [Fact]
    public void CancelWithReason_ShouldRequireReasonAndBlockTerminalMutations()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Bakery Surplus",
            "Buns",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Pack,
            12m,
            FixedNow);

        Assert.Throws<ArgumentException>(() => offer.CancelWithReason("   ", FixedNow.AddMinutes(1)));

        offer.CancelWithReason("Kitchen closed early due to power outage.", FixedNow.AddMinutes(2));
        Assert.Equal(FoodOfferStatus.Cancelled, offer.Status);
        Assert.Equal("Kitchen closed early due to power outage.", offer.CancellationReason);
        Assert.NotNull(offer.CancelledAtUtc);

        Assert.Throws<InvalidOperationException>(() =>
            offer.AdjustTotalQuantity(15m, FixedNow.AddMinutes(3)));
        Assert.Throws<InvalidOperationException>(() =>
            offer.CancelWithReason("Duplicate", FixedNow.AddMinutes(4)));
    }
}
