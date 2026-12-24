namespace FoodLoop.Modules.Claims.Domain;

/// <summary>
/// Transactional outbox event persisted atomically alongside claim creation and state transitions.
/// </summary>
public sealed class ClaimOutboxEvent
{
    public const int MaxEventTypeLength = 64;
    public const int MaxPayloadLength = 4000;

    public Guid Id { get; private set; }
    public Guid ClaimId { get; private set; }
    public Guid OfferId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string PayloadJson { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? PublishedAtUtc { get; private set; }
    public int AttemptCount { get; private set; }

    private ClaimOutboxEvent()
    {
    }

    public static ClaimOutboxEvent Create(
        Guid claimId,
        Guid offerId,
        string eventType,
        string payloadJson,
        DateTimeOffset createdAtUtc)
    {
        return new ClaimOutboxEvent
        {
            Id = Guid.NewGuid(),
            ClaimId = claimId,
            OfferId = offerId,
            EventType = eventType.Trim(),
            PayloadJson = payloadJson.Length > MaxPayloadLength ? payloadJson[..MaxPayloadLength] : payloadJson,
            CreatedAtUtc = createdAtUtc,
            AttemptCount = 0
        };
    }

    public void MarkPublished(DateTimeOffset publishedAtUtc)
    {
        PublishedAtUtc = publishedAtUtc;
        AttemptCount++;
    }
}
