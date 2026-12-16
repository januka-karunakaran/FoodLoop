using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferSafetyAndDraftEditTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SetSafetyDetails_AndUpdateDraftDetails_ShouldPreserveDonorProvidedValues()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Vegetable Rice Packs",
            "Freshly cooked",
            FoodCategory.PreparedMeals,
            MeasurementUnit.Portion,
            20m,
            FixedNow);

        offer.SetPickupWindowAndLocation(
            FixedNow.AddHours(1),
            FixedNow.AddHours(3),
            FixedNow.AddHours(4),
            "12 Temple Rd",
            "Kandy",
            "Kandy",
            7.2906,
            80.6337,
            FixedNow);

        offer.SetSafetyDetails(
            StorageCondition.HotHeld,
            "Contains soy and sesame oil. Prepared in nut-free kitchen.",
            "Keep above 60C until handover; reheat to 75C before serving.",
            FixedNow.AddMinutes(-30),
            FixedNow.AddHours(5),
            donorSafetyAttestationConfirmed: true,
            FixedNow);

        Assert.True(offer.HasSafetyDetails);
        Assert.Equal("Contains soy and sesame oil. Prepared in nut-free kitchen.", offer.AllergenInfo);
        Assert.Equal("Keep above 60C until handover; reheat to 75C before serving.", offer.HandlingNotes);

        // Editing draft title & quantity preserves both pickup & safety details verbatim
        offer.UpdateDraftDetails(
            "Updated Vegetable Rice Packs",
            "Updated description",
            FoodCategory.PreparedMeals,
            MeasurementUnit.Pack,
            25m,
            FixedNow.AddMinutes(5));

        Assert.Equal("Updated Vegetable Rice Packs", offer.Title);
        Assert.Equal(25m, offer.TotalQuantity);
        Assert.Equal(MeasurementUnit.Pack, offer.Unit);
        Assert.True(offer.HasValidPickupLocationAndWindow);
        Assert.True(offer.HasSafetyDetails);
        Assert.Equal("Contains soy and sesame oil. Prepared in nut-free kitchen.", offer.AllergenInfo);
    }

    [Fact]
    public void SetSafetyDetails_WithInvalidDatesOrNonDraftStatus_ShouldThrow()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Dairy Batch",
            "Milk cartons",
            FoodCategory.DairyAndChilled,
            MeasurementUnit.Liter,
            10m,
            FixedNow);

        // BestBefore in the past
        Assert.Throws<ArgumentException>(() =>
            offer.SetSafetyDetails(StorageCondition.Chilled, "Contains milk", null, null, FixedNow.AddMinutes(-1), true, FixedNow));

        // PreparedAt in the future
        Assert.Throws<ArgumentException>(() =>
            offer.SetSafetyDetails(StorageCondition.Chilled, "Contains milk", null, FixedNow.AddMinutes(10), FixedNow.AddHours(2), true, FixedNow));

        // Non-Draft status blocks safety edits
        offer.Publish(FixedNow.AddMinutes(1));
        Assert.Throws<InvalidOperationException>(() =>
            offer.SetSafetyDetails(StorageCondition.Chilled, "Contains milk", null, null, FixedNow.AddHours(2), true, FixedNow.AddMinutes(2)));
    }
}
