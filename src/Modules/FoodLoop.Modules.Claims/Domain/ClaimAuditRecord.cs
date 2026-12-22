namespace FoodLoop.Modules.Claims.Domain;

/// <summary>
/// Strictly append-only audit record for claim and reservation lifecycle transitions.
/// </summary>
public sealed class ClaimAuditRecord
{
    public const int MaxSummaryLength = 500;

    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid OfferId { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public ClaimStatus? PreviousStatus { get; private set; }
    public ClaimStatus NewStatus { get; private set; }
    public decimal Quantity { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private ClaimAuditRecord()
    {
    }

    public static ClaimAuditRecord Create(
        Guid claimId,
        Guid offerId,
        Guid? actorAccountId,
        string eventType,
        ClaimStatus? previousStatus,
        ClaimStatus newStatus,
        decimal quantity,
        string summary,
        DateTimeOffset occurredAtUtc)
    {
        return new ClaimAuditRecord
        {
            Id = Guid.NewGuid(),
            ClaimId = claimId,
            OfferId = offerId,
            ActorAccountId = actorAccountId,
            EventType = eventType.Trim(),
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Quantity = quantity,
            Summary = summary.Length > MaxSummaryLength ? summary[..MaxSummaryLength] : summary,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
