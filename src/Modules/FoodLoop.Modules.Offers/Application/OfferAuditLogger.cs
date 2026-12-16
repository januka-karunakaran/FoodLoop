using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;

namespace FoodLoop.Modules.Offers.Application;

public interface IOfferAuditLogger
{
    void Record(
        FoodOffer offer,
        Guid? actorAccountId,
        OfferAuditEventType eventType,
        FoodOfferStatus? previousStatus,
        decimal? previousTotalQuantity,
        decimal? previousReservedQuantity,
        string summary);
}

/// <summary>
/// Appends immutable offer quantity/status audit records to the current OffersDbContext unit of work.
/// </summary>
public sealed class OfferAuditLogger(
    OffersDbContext dbContext,
    TimeProvider timeProvider) : IOfferAuditLogger
{
    public void Record(
        FoodOffer offer,
        Guid? actorAccountId,
        OfferAuditEventType eventType,
        FoodOfferStatus? previousStatus,
        decimal? previousTotalQuantity,
        decimal? previousReservedQuantity,
        string summary)
    {
        ArgumentNullException.ThrowIfNull(offer);

        var record = OfferAuditRecord.Create(
            offer.Id,
            offer.DonorOrganizationId,
            actorAccountId,
            eventType,
            previousStatus,
            offer.Status,
            previousTotalQuantity,
            offer.TotalQuantity,
            previousReservedQuantity,
            offer.ReservedQuantity,
            summary,
            timeProvider.GetUtcNow());

        dbContext.OfferAuditRecords.Add(record);
    }
}
