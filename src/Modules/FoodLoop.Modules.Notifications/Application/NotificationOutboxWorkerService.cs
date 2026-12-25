using System.Text.Json;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record OutboxDispatchBatchResult(
    int ProcessedCount,
    int RetriedCount,
    int DeadLetteredCount,
    int SkippedDuplicatesCount);

public interface INotificationOutboxWorkerRepository
{
    Task<OutboxDispatchBatchResult> ProcessNextBatchAsync(
        int batchSize,
        DateTimeOffset utcNow,
        Func<NotificationOutboxEvent, IReadOnlySet<Guid>, CancellationToken, Task<(bool AllSucceeded, int SkippedDuplicates, string? LastError, IReadOnlyList<NotificationDeliveryLog> NewLogs)>> processEvent,
        CancellationToken cancellationToken);
}

public interface INotificationOutboxWorkerService
{
    Task<OutboxDispatchBatchResult> DispatchPendingAsync(
        int batchSize = 20,
        CancellationToken cancellationToken = default);
}

public sealed class NotificationOutboxWorkerRepository(
    NotificationsDbContext dbContext) : INotificationOutboxWorkerRepository
{
    public async Task<OutboxDispatchBatchResult> ProcessNextBatchAsync(
        int batchSize,
        DateTimeOffset utcNow,
        Func<NotificationOutboxEvent, IReadOnlySet<Guid>, CancellationToken, Task<(bool AllSucceeded, int SkippedDuplicates, string? LastError, IReadOnlyList<NotificationDeliveryLog> NewLogs)>> processEvent,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
        try
        {
            var pending = await dbContext.NotificationOutboxEvents
                .FromSqlInterpolated(
                    $"SELECT * FROM notifications.notification_outbox_events WHERE \"Status\" = 'Pending' AND \"NextAttemptAtUtc\" <= {utcNow} ORDER BY \"NextAttemptAtUtc\" ASC LIMIT {batchSize} FOR UPDATE SKIP LOCKED")
                .ToListAsync(cancellationToken);

            var processed = 0;
            var retried = 0;
            var deadLettered = 0;
            var skippedTotal = 0;

            foreach (var evt in pending)
            {
                var deliveredRecipients = (await dbContext.NotificationDeliveryLogs
                    .AsNoTracking()
                    .Where(l => l.OutboxEventId == evt.Id
                                && l.Channel == DeliveryChannel.Email
                                && l.Status == DeliveryAttemptStatus.Succeeded)
                    .Select(l => l.RecipientAccountId)
                    .ToListAsync(cancellationToken))
                    .ToHashSet();

                var (allSucceeded, skipped, lastError, newLogs) = await processEvent(evt, deliveredRecipients, cancellationToken);
                skippedTotal += skipped;
                if (newLogs.Count > 0)
                {
                    dbContext.NotificationDeliveryLogs.AddRange(newLogs);
                }

                if (allSucceeded)
                {
                    evt.MarkProcessed(utcNow);
                    processed++;
                }
                else
                {
                    var backoff = NotificationOutboxWorkerService.ComputeRetryDelay(evt.AttemptCount + 1);
                    evt.RecordFailure(lastError ?? "Delivery failed.", utcNow, backoff);
                    if (evt.Status == OutboxEventStatus.DeadLettered)
                    {
                        deadLettered++;
                    }
                    else
                    {
                        retried++;
                    }
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return new OutboxDispatchBatchResult(processed, retried, deadLettered, skippedTotal);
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
/// Dispatches pending notification outbox events with idempotent per-recipient deduplication and exponential backoff retries.
/// </summary>
public sealed class NotificationOutboxWorkerService(
    INotificationOutboxWorkerRepository repository,
    INotificationEmailDispatcher emailDispatcher,
    TimeProvider timeProvider) : INotificationOutboxWorkerService
{
    private sealed record OutboxEnvelope(
        NotificationEventType EventType,
        List<Guid> RecipientAccountIds,
        string Title,
        string Body);

    public static TimeSpan ComputeRetryDelay(int attemptNumber)
    {
        var minutes = Math.Min(60, Math.Pow(2, Math.Max(0, attemptNumber - 1)));
        return TimeSpan.FromMinutes(minutes);
    }

    public Task<OutboxDispatchBatchResult> DispatchPendingAsync(
        int batchSize = 20,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var normalizedBatch = batchSize is < 1 or > 200 ? 20 : batchSize;

        return repository.ProcessNextBatchAsync(
            normalizedBatch,
            now,
            async (evt, alreadyDelivered, ct) =>
            {
                OutboxEnvelope? envelope;
                try
                {
                    envelope = JsonSerializer.Deserialize<OutboxEnvelope>(evt.PayloadJson);
                }
                catch (JsonException ex)
                {
                    return (false, 0, $"Invalid payload JSON: {ex.Message}", []);
                }

                if (envelope is null || envelope.RecipientAccountIds is null || envelope.RecipientAccountIds.Count == 0)
                {
                    return (false, 0, "Empty outbox envelope recipients.", []);
                }

                var attemptNumber = evt.AttemptCount + 1;
                var logs = new List<NotificationDeliveryLog>();
                var allSucceeded = true;
                var skipped = 0;
                string? lastError = null;

                foreach (var recipientId in envelope.RecipientAccountIds.Distinct())
                {
                    if (alreadyDelivered.Contains(recipientId))
                    {
                        skipped++;
                        continue;
                    }

                    var res = await emailDispatcher.DispatchToAccountAsync(
                        recipientId,
                        envelope.EventType,
                        envelope.Title,
                        envelope.Body,
                        ct);

                    if (res.IsSuccess)
                    {
                        logs.Add(NotificationDeliveryLog.Succeeded(evt.Id, recipientId, DeliveryChannel.Email, attemptNumber, now));
                    }
                    else
                    {
                        allSucceeded = false;
                        lastError = $"{res.Error.Code}: {res.Error.Message}";
                        logs.Add(NotificationDeliveryLog.Failed(evt.Id, recipientId, DeliveryChannel.Email, attemptNumber, lastError, now));
                    }
                }

                return (allSucceeded, skipped, lastError, logs);
            },
            cancellationToken);
    }
}
