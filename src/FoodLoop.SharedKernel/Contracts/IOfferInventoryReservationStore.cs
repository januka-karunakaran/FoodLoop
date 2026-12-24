namespace FoodLoop.SharedKernel.Contracts;

public sealed record OfferReservationAllocationResult(
    Guid OfferId,
    Guid DonorOrganizationId,
    string UnitCode,
    DateTimeOffset PickupWindowEndUtc,
    DateTimeOffset OfferExpiresAtUtc,
    decimal AllocatedQuantity,
    decimal RemainingAvailableQuantity);

public sealed record OfferReservationReleaseResult(
    Guid OfferId,
    decimal ReleasedQuantity,
    decimal RemainingAvailableQuantity);

/// <summary>
/// Cross-module transaction-safe inventory reservation store using database row-level locks.
/// </summary>
public interface IOfferInventoryReservationStore
{
    Task<Result<OfferReservationAllocationResult>> AllocateWithRowLockAsync(
        Guid offerId,
        decimal quantity,
        string? expectedUnitCode,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken,
        int? expectedConcurrencyVersion = null);

    Task<Result<OfferReservationReleaseResult>> ReleaseWithRowLockAsync(
        Guid offerId,
        decimal quantity,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
