using System.Text.Json;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

public interface INotificationRepository
{
    Task AddWithOutboxTransactionAsync(
        IReadOnlyList<NotificationMessage> messages,
        NotificationOutboxEvent outboxEvent,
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
