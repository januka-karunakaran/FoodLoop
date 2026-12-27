namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Public-safe offer metadata used for saved-search matching alerts (never includes street addresses or donor contact details).
/// </summary>
public sealed record PublishedOfferAlertContext(
    Guid OfferId,
    string Title,
    string Category,
    string PublicAreaLabel,
    double Latitude,
    double Longitude,
    decimal AvailableQuantity,
    string UnitCode);

/// <summary>
/// Generates matching saved-search alerts when an eligible offer is published.
/// </summary>
public interface IMatchingOfferAlertPublisher
{
    Task<Result<int>> NotifyMatchingSubscribersAsync(
        PublishedOfferAlertContext offer,
        CancellationToken cancellationToken);
}
