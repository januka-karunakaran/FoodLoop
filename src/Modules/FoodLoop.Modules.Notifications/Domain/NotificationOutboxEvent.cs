using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Domain;

public enum OutboxEventStatus
{
    Pending = 1,
    Processed = 2,
    DeadLettered = 3
}

/// <summary>
/// Transactional outbox record for reliable asynchronous email/SignalR notification dispatch.
/// </summary>
public sealed class NotificationOutboxEvent
{
    public const int MaxErrorLength = 1000;
    public const int DefaultMaxAttempts = 5;

    public Guid Id { get; private set; }
    public NotificationEventType EventType { get; private set; }
    public string PayloadJson { get; private set; } = string.Empty;
    public string? DeduplicationKey { get; private set; }
    public OutboxEventStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public int MaxAttempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset NextAttemptAtUtc { get; private set; }
    public DateTimeOffset? ProcessedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private NotificationOutboxEvent()
    {
    }

    public static NotificationOutboxEvent Create(
        NotificationEventType eventType,
        string payloadJson,
        string? deduplicationKey,
        DateTimeOffset utcNow,
        int maxAttempts = DefaultMaxAttempts)
        => new()
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            PayloadJson = payloadJson,
            DeduplicationKey = string.IsNullOrWhiteSpace(deduplicationKey) ? null : deduplicationKey.Trim(),
            Status = OutboxEventStatus.Pending,
            AttemptCount = 0,
            MaxAttempts = maxAttempts < 1 ? DefaultMaxAttempts : maxAttempts,
            NextAttemptAtUtc = utcNow,
            CreatedAtUtc = utcNow
        };

    public void MarkProcessed(DateTimeOffset utcNow)
    {
        Status = OutboxEventStatus.Processed;
        ProcessedAtUtc = utcNow;
        LastError = null;
    }

    public void RecordFailure(string error, DateTimeOffset utcNow, TimeSpan retryDelay)
    {
        AttemptCount++;
        var trimmed = string.IsNullOrWhiteSpace(error) ? "Unknown delivery failure" : error.Trim();
        LastError = trimmed.Length > MaxErrorLength ? trimmed[..MaxErrorLength] : trimmed;

        if (AttemptCount >= MaxAttempts)
        {
            Status = OutboxEventStatus.DeadLettered;
        }
        else
        {
            Status = OutboxEventStatus.Pending;
            NextAttemptAtUtc = utcNow.Add(retryDelay);
        }
    }
}
