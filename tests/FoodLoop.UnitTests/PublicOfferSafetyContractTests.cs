using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class PublicOfferSafetyContractTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PublicPublishedOfferResponse_ShouldIncludeNonCertificationNoticeAndOmitPrivateAddress()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Evening Bread",
            "Assorted loaves",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Loaf,
            12m,
            FixedNow);

        offer.SetPickupWindowAndLocation(
            FixedNow.AddHours(1),
            FixedNow.AddHours(3),
            FixedNow.AddHours(4),
            "99 Private Bakery Lane",
            "Colombo",
            "Colombo",
            6.9271,
            79.8612,
            FixedNow);

        offer.SetSafetyDetails(
            StorageCondition.Ambient,
            "Contains wheat gluten and milk",
            "Keep sealed until pickup",
            FixedNow.AddMinutes(-20),
            FixedNow.AddHours(6),
            donorSafetyAttestationConfirmed: true,
            FixedNow);

        offer.PublishForMarketplace(FixedNow);

        var publicPayload = PublicPublishedOfferResponse.FromOffer(offer);

        Assert.Equal("Colombo", publicPayload.PickupCity);
        Assert.Equal("Contains wheat gluten and milk", publicPayload.SafetyDisclosure.DonorAllergenDeclaration);
        Assert.Equal("Keep sealed until pickup", publicPayload.SafetyDisclosure.DonorHandlingNotes);
        Assert.False(publicPayload.SafetyDisclosure.PlatformCertifiesFoodSafety);
        Assert.Contains("does not inspect, test, or certify", publicPayload.SafetyDisclosure.NonCertificationNotice, StringComparison.OrdinalIgnoreCase);

        // Public contract must not expose precise pickup address or creator account ID
        Assert.Null(typeof(PublicPublishedOfferResponse).GetProperty("PickupAddress"));
        Assert.Null(typeof(PublicPublishedOfferResponse).GetProperty("CreatedByAccountId"));
    }
}
