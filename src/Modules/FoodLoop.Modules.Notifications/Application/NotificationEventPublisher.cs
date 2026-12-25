using System.Text.Json;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Notifications.Application;

public interface INotificationRepository
{
    Task AddWithOutboxTransactionAsync(
        IReadOnlyList<NotificationMessage> messages,
        NotificationOutboxEvent outboxEvent,
        CancellationToken cancellationToken);

    Task<(IReadOnlyList<NotificationMessage> Items, int TotalCount, int UnreadCount)> GetPagedForRecipientAsync(
        Guid recipientAccountId,
        bool? unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<NotificationMessage>> MarkAsReadAsync(
        Guid recipientAccountId,
        Guid notificationId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<int> MarkAllAsReadAsync(
        Guid recipientAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<bool> ExistsOutboxByDeduplicationKeyAsync(
        string deduplicationKey,
        CancellationToken cancellationToken);
}

public sealed class NotificationRepository(NotificationsDbContext dbContext) : INotificationRepository
{
    public async Task AddWithOutboxTransactionAsync(
        IReadOnlyList<NotificationMessage> messages,
        NotificationOutboxEvent outboxEvent,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.NotificationMessages.AddRange(messages);
            dbContext.NotificationOutboxEvents.Add(outboxEvent);
            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (Exception)
        {
            await tx.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<(IReadOnlyList<NotificationMessage> Items, int TotalCount, int UnreadCount)> GetPagedForRecipientAsync(
        Guid recipientAccountId,
        bool? unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var baseQuery = dbContext.NotificationMessages
            .AsNoTracking()
            .Where(m => m.RecipientAccountId == recipientAccountId);

        var unreadCount = await baseQuery.CountAsync(m => !m.IsRead, cancellationToken);
        var filtered = unreadOnly == true ? baseQuery.Where(m => !m.IsRead) : baseQuery;
        var totalCount = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderByDescending(m => m.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount, unreadCount);
    }

    public async Task<Result<NotificationMessage>> MarkAsReadAsync(
        Guid recipientAccountId,
        Guid notificationId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var message = await dbContext.NotificationMessages
            .FirstOrDefaultAsync(m => m.Id == notificationId, cancellationToken);

        if (message is null)
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.not_found", "Notification was not found."));
        }

        if (message.RecipientAccountId != recipientAccountId)
        {
            return Result.Failure<NotificationMessage>(
                new Error("notifications.forbidden", "You do not have permission to modify this notification."));
        }

        message.MarkAsRead(utcNow);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(message);
    }

    public Task<int> MarkAllAsReadAsync(
        Guid recipientAccountId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
        => dbContext.NotificationMessages
            .Where(m => m.RecipientAccountId == recipientAccountId && !m.IsRead)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsRead, true)
                .SetProperty(m => m.ReadAtUtc, utcNow),
                cancellationToken);

    public Task<bool> ExistsOutboxByDeduplicationKeyAsync(
        string deduplicationKey,
        CancellationToken cancellationToken)
        => dbContext.NotificationOutboxEvents
            .AsNoTracking()
            .AnyAsync(o => o.DeduplicationKey == deduplicationKey, cancellationToken);
}

/// <summary>
/// Validates notification event contracts and atomically persists per-recipient messages and an outbox event.
/// </summary>
public sealed class NotificationEventPublisher(
    INotificationRepository repository,
    TimeProvider timeProvider) : INotificationEventPublisher
{
    public async Task<Result<int>> PublishAsync(
        NotificationEventPayload payload,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload.RecipientAccountIds is null || payload.RecipientAccountIds.Count == 0)
        {
            return Result.Failure<int>(
                new Error("notifications.no_recipients", "At least one recipient account ID is required."));
        }

        if (payload.RecipientAccountIds.Any(id => id == Guid.Empty))
        {
            return Result.Failure<int>(
                new Error("notifications.invalid_recipient", "RecipientAccountIds cannot contain an empty GUID."));
        }

        var distinctRecipients = payload.RecipientAccountIds.Distinct().ToList();
        var now = timeProvider.GetUtcNow();
        var messages = new List<NotificationMessage>(distinctRecipients.Count);

        foreach (var recipientId in distinctRecipients)
        {
            var created = NotificationMessage.Create(
                recipientId,
                payload.EventType,
                payload.Title,
                payload.Body,
                payload.ReferenceType,
                payload.ReferenceId,
                payload.IsMandatory,
                payload.DeduplicationKey,
                now);

            if (created.IsFailure)
            {
                return Result.Failure<int>(created.Error);
            }

            messages.Add(created.Value);
        }

        var serializedPayload = JsonSerializer.Serialize(new
        {
            payload.EventType,
            RecipientAccountIds = distinctRecipients,
            MessageIds = messages.Select(m => m.Id).ToList(),
            payload.Title,
            payload.Body,
            payload.ReferenceType,
            payload.ReferenceId,
            IsMandatory = messages.Any(m => m.IsMandatory)
        });

        var outboxEvent = NotificationOutboxEvent.Create(
            payload.EventType,
            serializedPayload,
            payload.DeduplicationKey,
            now);

        await repository.AddWithOutboxTransactionAsync(messages, outboxEvent, cancellationToken);
        return Result.Success(messages.Count);
    }
}
