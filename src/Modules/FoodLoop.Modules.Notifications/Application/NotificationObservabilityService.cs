using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record NotificationDeliveryMetricsDto(
    int TotalMessagesCount,
    int UnreadMessagesCount,
    int PendingOutboxCount,
    int ProcessedOutboxCount,
    int DeadLetteredOutboxCount,
    int SucceededDeliveriesCount,
    int FailedDeliveriesCount);

public interface INotificationObservabilityService
{
    Task<NotificationDeliveryMetricsDto> GetDeliveryMetricsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Provides operational delivery and outbox observability metrics for administrators.
/// </summary>
public sealed class NotificationObservabilityService(NotificationsDbContext dbContext) : INotificationObservabilityService
{
    public async Task<NotificationDeliveryMetricsDto> GetDeliveryMetricsAsync(CancellationToken cancellationToken)
    {
        var totalMessages = await dbContext.NotificationMessages.AsNoTracking().CountAsync(cancellationToken);
        var unreadMessages = await dbContext.NotificationMessages.AsNoTracking().CountAsync(m => !m.IsRead, cancellationToken);
        var pendingOutbox = await dbContext.NotificationOutboxEvents.AsNoTracking().CountAsync(o => o.Status == OutboxEventStatus.Pending, cancellationToken);
        var processedOutbox = await dbContext.NotificationOutboxEvents.AsNoTracking().CountAsync(o => o.Status == OutboxEventStatus.Processed, cancellationToken);
        var deadLetteredOutbox = await dbContext.NotificationOutboxEvents.AsNoTracking().CountAsync(o => o.Status == OutboxEventStatus.DeadLettered, cancellationToken);
        var succeededDeliveries = await dbContext.NotificationDeliveryLogs.AsNoTracking().CountAsync(l => l.Status == DeliveryAttemptStatus.Succeeded, cancellationToken);
        var failedDeliveries = await dbContext.NotificationDeliveryLogs.AsNoTracking().CountAsync(l => l.Status == DeliveryAttemptStatus.Failed, cancellationToken);

        return new NotificationDeliveryMetricsDto(
            totalMessages,
            unreadMessages,
            pendingOutbox,
            processedOutbox,
            deadLetteredOutbox,
            succeededDeliveries,
            failedDeliveries);
    }
}
