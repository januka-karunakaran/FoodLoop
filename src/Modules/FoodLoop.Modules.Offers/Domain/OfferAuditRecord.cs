namespace FoodLoop.Modules.Offers.Domain;

public enum OfferAuditEventType
{
    DraftCreated = 1,
    DraftUpdated = 2,
    PickupUpdated = 3,
    SafetyUpdated = 4,
    Published = 5,
    QuantityAdjusted = 6,
    Cancelled = 7,
    ReservationAllocated = 8,
    ReservationReleased = 9,
    Collected = 10,
    Expired = 11,
    RemovedByModeration = 12
}

/// <summary>
/// Strictly immutable, append-only audit record capturing food offer quantity and status transitions.
/// </summary>
public sealed class OfferAuditRecord
{
    public const int MaxSummaryLength = 500;

    private OfferAuditRecord()
    {
    }

    public Guid Id { get; private init; }

    public Guid OfferId { get; private init; }

    public Guid DonorOrganizationId { get; private init; }

    public Guid? ActorAccountId { get; private init; }

    public OfferAuditEventType EventType { get; private init; }

    public FoodOfferStatus? PreviousStatus { get; private init; }

    public FoodOfferStatus NewStatus { get; private init; }

    public decimal? PreviousTotalQuantity { get; private init; }

    public decimal NewTotalQuantity { get; private init; }

    public decimal? PreviousReservedQuantity { get; private init; }

    public decimal NewReservedQuantity { get; private init; }

    public string Summary { get; private init; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; private init; }

    public static OfferAuditRecord Create(
        Guid offerId,
        Guid donorOrganizationId,
        Guid? actorAccountId,
        OfferAuditEventType eventType,
        FoodOfferStatus? previousStatus,
        FoodOfferStatus newStatus,
        decimal? previousTotalQuantity,
        decimal newTotalQuantity,
        decimal? previousReservedQuantity,
        decimal newReservedQuantity,
        string summary,
        DateTimeOffset occurredAtUtc)
    {
        if (offerId == Guid.Empty)
        {
            throw new ArgumentException("OfferId cannot be empty.", nameof(offerId));
        }

        if (donorOrganizationId == Guid.Empty)
        {
            throw new ArgumentException("DonorOrganizationId cannot be empty.", nameof(donorOrganizationId));
        }

        if (!Enum.IsDefined(eventType))
        {
            throw new ArgumentOutOfRangeException(nameof(eventType), eventType, "Unsupported offer audit event type.");
        }

        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new ArgumentException("Audit summary is required.", nameof(summary));
        }

        var trimmed = summary.Trim();
        if (trimmed.Length > MaxSummaryLength)
        {
            trimmed = trimmed[..MaxSummaryLength];
        }

        return new OfferAuditRecord
        {
            Id = Guid.NewGuid(),
            OfferId = offerId,
            DonorOrganizationId = donorOrganizationId,
            ActorAccountId = actorAccountId == Guid.Empty ? null : actorAccountId,
            EventType = eventType,
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            PreviousTotalQuantity = previousTotalQuantity,
            NewTotalQuantity = newTotalQuantity,
            PreviousReservedQuantity = previousReservedQuantity,
            NewReservedQuantity = newReservedQuantity,
            Summary = trimmed,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
