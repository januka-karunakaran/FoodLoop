namespace FoodLoop.SharedKernel.Contracts;

public sealed record NotificationRealtimeMessage(
    Guid NotificationId,
    NotificationEventType EventType,
    string Title,
    string Body,
    string? ReferenceType,
    Guid? ReferenceId,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Pushes real-time notifications to authenticated user and organization SignalR groups.
/// </summary>
public interface INotificationRealtimePusher
{
    Task PushToUserAsync(
        Guid recipientAccountId,
        NotificationRealtimeMessage message,
        CancellationToken cancellationToken = default);

    Task PushToOrganizationAsync(
        Guid organizationId,
        NotificationRealtimeMessage message,
        CancellationToken cancellationToken = default);
}
