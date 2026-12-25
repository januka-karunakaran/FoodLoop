using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Domain;

/// <summary>
/// Represents an in-app notification message addressed to a single recipient account.
/// </summary>
public sealed class NotificationMessage
{
    public const int MaxTitleLength = 200;
    public const int MaxBodyLength = 2000;
    public const int MaxReferenceTypeLength = 64;
    public const int MaxDeduplicationKeyLength = 200;

    public Guid Id { get; private set; }
    public Guid RecipientAccountId { get; private set; }
    public NotificationEventType EventType { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public string? ReferenceType { get; private set; }
    public Guid? ReferenceId { get; private set; }
    public bool IsMandatory { get; private set; }
    public bool IsRead { get; private set; }
    public DateTimeOffset? ReadAtUtc { get; private set; }
    public string? DeduplicationKey { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private NotificationMessage()
    {
    }

    public static Result<NotificationMessage> Create(
        Guid recipientAccountId,
        NotificationEventType eventType,
        string title,
        string body,
        string? referenceType,
        Guid? referenceId,
        bool isMandatory,
        string? deduplicationKey,
        DateTimeOffset utcNow)
    {
        if (recipientAccountId == Guid.Empty)
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.invalid_recipient", "RecipientAccountId cannot be empty."));
        }

        if (!Enum.IsDefined(eventType))
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.invalid_event_type", "Notification event type is not recognized."));
        }

        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > MaxTitleLength)
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.invalid_title", $"Title is required and must not exceed {MaxTitleLength} characters."));
        }

        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > MaxBodyLength)
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.invalid_body", $"Body is required and must not exceed {MaxBodyLength} characters."));
        }

        var normalizedRefType = string.IsNullOrWhiteSpace(referenceType) ? null : referenceType.Trim();
        if (normalizedRefType is not null && normalizedRefType.Length > MaxReferenceTypeLength)
        {
            normalizedRefType = normalizedRefType[..MaxReferenceTypeLength];
        }

        var normalizedDedup = string.IsNullOrWhiteSpace(deduplicationKey) ? null : deduplicationKey.Trim();
        if (normalizedDedup is not null && normalizedDedup.Length > MaxDeduplicationKeyLength)
        {
            normalizedDedup = normalizedDedup[..MaxDeduplicationKeyLength];
        }

        return Result.Success(new NotificationMessage
        {
            Id = Guid.NewGuid(),
            RecipientAccountId = recipientAccountId,
            EventType = eventType,
            Title = title.Trim(),
            Body = body.Trim(),
            ReferenceType = normalizedRefType,
            ReferenceId = referenceId == Guid.Empty ? null : referenceId,
            IsMandatory = isMandatory || IsMandatoryByPolicy(eventType),
            IsRead = false,
            DeduplicationKey = normalizedDedup,
            CreatedAtUtc = utcNow
        });
    }

    public static bool IsMandatoryByPolicy(NotificationEventType eventType)
        => eventType is NotificationEventType.ClaimAccepted
            or NotificationEventType.ClaimRejected
            or NotificationEventType.ClaimCancelled
            or NotificationEventType.ReservationExpiringSoon
            or NotificationEventType.ReservationExpired
            or NotificationEventType.HandoverCompleted
            or NotificationEventType.OfferModerationRemoved
            or NotificationEventType.OrganizationSuspended
            or NotificationEventType.OrganizationReinstated;

    public void MarkAsRead(DateTimeOffset utcNow)
    {
        if (!IsRead)
        {
            IsRead = true;
            ReadAtUtc = utcNow;
        }
    }
}
