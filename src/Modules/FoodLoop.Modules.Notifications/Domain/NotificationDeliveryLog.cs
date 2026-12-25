namespace FoodLoop.Modules.Notifications.Domain;

public enum DeliveryChannel
{
    Email = 1,
    SignalR = 2
}

public enum DeliveryAttemptStatus
{
    Succeeded = 1,
    Failed = 2
}

/// <summary>
/// Tracks per-recipient channel delivery attempts for idempotency and failure observability.
/// </summary>
public sealed class NotificationDeliveryLog
{
    public const int MaxErrorSummaryLength = 500;

    public Guid Id { get; private set; }
    public Guid OutboxEventId { get; private set; }
    public Guid RecipientAccountId { get; private set; }
    public DeliveryChannel Channel { get; private set; }
    public DeliveryAttemptStatus Status { get; private set; }
    public int AttemptNumber { get; private set; }
    public string? ErrorSummary { get; private set; }
    public DateTimeOffset AttemptedAtUtc { get; private set; }

    private NotificationDeliveryLog()
    {
    }

    public static NotificationDeliveryLog Succeeded(
        Guid outboxEventId,
        Guid recipientAccountId,
        DeliveryChannel channel,
        int attemptNumber,
        DateTimeOffset utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            OutboxEventId = outboxEventId,
            RecipientAccountId = recipientAccountId,
            Channel = channel,
            Status = DeliveryAttemptStatus.Succeeded,
            AttemptNumber = attemptNumber,
            AttemptedAtUtc = utcNow
        };

    public static NotificationDeliveryLog Failed(
        Guid outboxEventId,
        Guid recipientAccountId,
        DeliveryChannel channel,
        int attemptNumber,
        string errorSummary,
        DateTimeOffset utcNow)
    {
        var trimmed = string.IsNullOrWhiteSpace(errorSummary) ? "Delivery failed" : errorSummary.Trim();
        if (trimmed.Length > MaxErrorSummaryLength)
        {
            trimmed = trimmed[..MaxErrorSummaryLength];
        }

        return new()
        {
            Id = Guid.NewGuid(),
            OutboxEventId = outboxEventId,
            RecipientAccountId = recipientAccountId,
            Channel = channel,
            Status = DeliveryAttemptStatus.Failed,
            AttemptNumber = attemptNumber,
            ErrorSummary = trimmed,
            AttemptedAtUtc = utcNow
        };
    }
}
