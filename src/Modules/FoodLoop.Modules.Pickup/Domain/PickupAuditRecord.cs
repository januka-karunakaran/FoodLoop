namespace FoodLoop.Modules.Pickup.Domain;

/// <summary>
/// Strictly append-only audit record for pickup scheduling, collector assignment, and handover transitions.
/// </summary>
public sealed class PickupAuditRecord
{
    public const int MaxSummaryLength = 500;

    public Guid Id { get; private set; }
    public Guid PickupId { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public PickupStatus? PreviousStatus { get; private set; }
    public PickupStatus NewStatus { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private PickupAuditRecord()
    {
    }

    public static PickupAuditRecord Create(
        Guid pickupId,
        Guid claimId,
        Guid? actorAccountId,
        string eventType,
        PickupStatus? previousStatus,
        PickupStatus newStatus,
        string summary,
        DateTimeOffset occurredAtUtc)
    {
        var trimmedSummary = summary.Trim();
        if (trimmedSummary.Length > MaxSummaryLength)
        {
            trimmedSummary = trimmedSummary[..MaxSummaryLength];
        }

        return new PickupAuditRecord
        {
            Id = Guid.NewGuid(),
            PickupId = pickupId,
            ClaimId = claimId,
            ActorAccountId = actorAccountId,
            EventType = eventType.Trim(),
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Summary = trimmedSummary,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
