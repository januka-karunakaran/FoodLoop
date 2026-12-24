namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Coordinates atomic claim completion and excess inventory reconciliation when a pickup handover completes.
/// </summary>
public interface IPickupCompletionCoordinator
{
    Task<Result> CompleteClaimAndReconcileInventoryAsync(
        Guid claimId,
        Guid offerId,
        Guid pickupId,
        decimal actualCollectedQuantity,
        Guid actorAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
