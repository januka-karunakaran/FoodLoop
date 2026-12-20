using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.Modules.Offers.Application;

public sealed record PublicOfferSafetyDisclosure(
    StorageCondition? StorageCondition,
    string? DonorAllergenDeclaration,
    string? DonorHandlingNotes,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset? BestBeforeUtc,
    bool DonorSafetyAttestationConfirmed,
    bool PlatformCertifiesFoodSafety,
    string NonCertificationNotice)
{
    public const string DefaultNonCertificationNotice =
        "Food safety, allergen, and storage details are self-declared by the donor organization. FoodLoop does not inspect, test, or certify food safety or allergen absence.";

    public static PublicOfferSafetyDisclosure FromOffer(FoodOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        return new PublicOfferSafetyDisclosure(
            offer.StorageCondition,
            offer.AllergenInfo,
            offer.HandlingNotes,
            offer.PreparedAtUtc,
            offer.BestBeforeUtc,
            offer.DonorSafetyAttestationConfirmed,
            PlatformCertifiesFoodSafety: false,
            NonCertificationNotice: DefaultNonCertificationNotice);
    }
}

public sealed record PublicPublishedOfferResponse(
    Guid Id,
    Guid DonorOrganizationId,
    string Title,
    string Description,
    FoodCategory Category,
    MeasurementUnit Unit,
    FoodOfferStatus Status,
    decimal AvailableQuantity,
    string? PickupCity,
    string? PickupDistrict,
    DateTimeOffset? PickupWindowStartUtc,
    DateTimeOffset? PickupWindowEndUtc,
    DateTimeOffset? ExpiresAtUtc,
    PublicOfferSafetyDisclosure SafetyDisclosure)
{
    public static PublicPublishedOfferResponse FromOffer(FoodOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        return new PublicPublishedOfferResponse(
            offer.Id,
            offer.DonorOrganizationId,
            offer.Title,
            offer.Description,
            offer.Category,
            offer.Unit,
            offer.Status,
            offer.AvailableQuantity,
            offer.PickupCity,
            offer.PickupDistrict,
            offer.PickupWindowStartUtc,
            offer.PickupWindowEndUtc,
            offer.ExpiresAtUtc,
            PublicOfferSafetyDisclosure.FromOffer(offer));
    }
}
