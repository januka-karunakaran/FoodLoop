namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Controlled notification event types across FoodLoop workflows.
/// </summary>
public enum NotificationEventType
{
    ClaimSubmitted = 1,
    ClaimAccepted = 2,
    ClaimRejected = 3,
    ClaimCancelled = 4,
    ReservationExpiringSoon = 5,
    ReservationExpired = 6,
    PickupScheduled = 7,
    CollectorAssigned = 8,
    CollectorEnRoute = 9,
    CollectorArrived = 10,
    HandoverCompleted = 11,
    IssueReported = 12,
    ModerationActionTaken = 13,
    OfferModerationRemoved = 14,
    OrganizationSuspended = 15,
    OrganizationReinstated = 16,
    MatchingOfferPublished = 17
}

public sealed record NotificationEventPayload(
    NotificationEventType EventType,
    IReadOnlyList<Guid> RecipientAccountIds,
    string Title,
    string Body,
    string? ReferenceType = null,
    Guid? ReferenceId = null,
    bool IsMandatory = false,
    string? DeduplicationKey = null);

/// <summary>
/// Cross-module contract for publishing domain notification events to validated recipients.
/// </summary>
public interface INotificationEventPublisher
{
    Task<Result<int>> PublishAsync(
        NotificationEventPayload payload,
        CancellationToken cancellationToken);
}
