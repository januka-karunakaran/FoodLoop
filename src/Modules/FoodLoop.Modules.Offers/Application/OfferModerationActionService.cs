using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

/// <summary>
/// Executes administrator moderation actions (hide/remove) on food offers while preserving audit history.
/// </summary>
public sealed class OfferModerationActionService(
    OffersDbContext dbContext,
    IOfferAuditLogger auditLogger,
    IOfferUncollectedReservationPolicy? uncollectedReservationPolicy = null) : IOfferModerationActionService
{
    public async Task<Result> HideOfferByModerationAsync(
        Guid offerId,
        string reason,
        Guid adminAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        if (offerId == Guid.Empty || string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(new Error("moderation.invalid_request", "OfferId and reason are required."));
        }

        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var offer = await dbContext.FoodOffers
                .FromSqlInterpolated($"SELECT * FROM offers.food_offers WHERE \"Id\" = {offerId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (offer is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure(new Error("offers.not_found", $"Offer '{offerId}' was not found."));
            }

            if (FoodOfferLifecycleStateMachine.IsTerminal(offer.Status))
            {
                await tx.RollbackAsync(cancellationToken);
                return Result.Failure(new Error(
                    "offers.already_terminal",
                    $"Offer '{offerId}' is already in terminal '{offer.Status}' status."));
            }

            var prevStatus = offer.Status;
            offer.RemoveByModeration(utcNow);

            auditLogger.Record(
                offer,
                adminAccountId,
                OfferAuditEventType.RemovedByModeration,
                prevStatus,
                offer.TotalQuantity,
                offer.ReservedQuantity,
                reason.Trim());

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            if (uncollectedReservationPolicy is not null)
            {
                await uncollectedReservationPolicy.ReleaseUncollectedForOfferAsync(offerId, utcNow, cancellationToken);
            }

            return Result.Success();
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
