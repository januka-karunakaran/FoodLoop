namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Cross-module contract allowing Moderation to hide/remove an offer while preserving history.
/// </summary>
public interface IOfferModerationActionService
{
    Task<Result> HideOfferByModerationAsync(
        Guid offerId,
        string reason,
        Guid adminAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
