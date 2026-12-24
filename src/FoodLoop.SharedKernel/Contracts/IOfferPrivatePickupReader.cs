namespace FoodLoop.SharedKernel.Contracts;

public sealed record OfferPrivatePickupDetails(
    Guid OfferId,
    string PickupAddress,
    string PickupCity,
    string PickupDistrict,
    double Latitude,
    double Longitude,
    DateTimeOffset PickupWindowStartUtc,
    DateTimeOffset PickupWindowEndUtc,
    string? HandlingNotes);

/// <summary>
/// Cross-module read contract for retrieving private pickup address and coordinates for authorized claims.
/// </summary>
public interface IOfferPrivatePickupReader
{
    Task<OfferPrivatePickupDetails?> GetPrivatePickupDetailsAsync(
        Guid offerId,
        CancellationToken cancellationToken);
}
