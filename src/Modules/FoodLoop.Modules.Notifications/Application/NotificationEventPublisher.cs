using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

public interface INotificationRepository
{
    Task AddRangeAsync(IReadOnlyList<NotificationMessage> messages, CancellationToken cancellationToken);
}

public sealed class NotificationRepository(NotificationsDbContext dbContext) : INotificationRepository
{
    public async Task AddRangeAsync(IReadOnlyList<NotificationMessage> messages, CancellationToken cancellationToken)
    {
        dbContext.NotificationMessages.AddRange(messages);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Validates notification event contracts and persists per-recipient notification messages.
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

        await repository.AddRangeAsync(messages, cancellationToken);
        return Result.Success(messages.Count);
    }
}
