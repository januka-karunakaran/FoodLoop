namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Cross-module policy contract allowing offer expiry to atomically expire and release uncollected reservations.
/// </summary>
public interface IOfferUncollectedReservationPolicy
{
    Task<int> ReleaseUncollectedForOfferAsync(
        Guid offerId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
