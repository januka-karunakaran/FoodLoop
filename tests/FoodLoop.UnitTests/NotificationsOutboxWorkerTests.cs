using System.Text.Json;
using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsOutboxWorkerTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class InMemoryWorkerRepo(List<NotificationOutboxEvent> outbox) : INotificationOutboxWorkerRepository
    {
        public List<NotificationDeliveryLog> Logs { get; } = [];

        public async Task<OutboxDispatchBatchResult> ProcessNextBatchAsync(
            int batchSize,
            DateTimeOffset utcNow,
            Func<NotificationOutboxEvent, IReadOnlySet<Guid>, CancellationToken, Task<(bool AllSucceeded, int SkippedDuplicates, string? LastError, IReadOnlyList<NotificationDeliveryLog> NewLogs)>> processEvent,
            CancellationToken cancellationToken)
        {
            var pending = outbox.Where(o => o.Status == OutboxEventStatus.Pending && o.NextAttemptAtUtc <= utcNow).Take(batchSize).ToList();
            int processed = 0, retried = 0, dead = 0, skippedTotal = 0;

            foreach (var evt in pending)
            {
                var delivered = Logs
                    .Where(l => l.OutboxEventId == evt.Id && l.Channel == DeliveryChannel.Email && l.Status == DeliveryAttemptStatus.Succeeded)
                    .Select(l => l.RecipientAccountId)
                    .ToHashSet();

                var (ok, skipped, err, newLogs) = await processEvent(evt, delivered, cancellationToken);
                skippedTotal += skipped;
                Logs.AddRange(newLogs);

                if (ok)
                {
                    evt.MarkProcessed(utcNow);
                    processed++;
                }
                else
                {
                    evt.RecordFailure(err ?? "Err", utcNow, NotificationOutboxWorkerService.ComputeRetryDelay(evt.AttemptCount + 1));
                    if (evt.Status == OutboxEventStatus.DeadLettered) dead++;
                    else retried++;
                }
            }

            return new OutboxDispatchBatchResult(processed, retried, dead, skippedTotal);
        }
    }

    private sealed class SelectiveEmailDispatcher(HashSet<Guid> failingAccounts) : INotificationEmailDispatcher
    {
        public List<Guid> DispatchedTo { get; } = [];

        public Task<Result> DispatchToAccountAsync(Guid recipientAccountId, NotificationEventType eventType, string subject, string body, CancellationToken cancellationToken)
        {
            DispatchedTo.Add(recipientAccountId);
            if (failingAccounts.Contains(recipientAccountId))
            {
                return Task.FromResult(Result.Failure(new Error("notifications.email_provider_error", "Transient failure")));
            }
            return Task.FromResult(Result.Success());
        }
    }

    [Fact]
    public async Task OutboxWorker_RetriesPartialFailure_SkipsAlreadyDeliveredOnRestart_AndDeadLettersAfterMax()
    {
        var now = new DateTimeOffset(2026, 12, 25, 11, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var r1 = Guid.NewGuid();
        var r2 = Guid.NewGuid();

        var json = JsonSerializer.Serialize(new
        {
            EventType = NotificationEventType.ClaimAccepted,
            RecipientAccountIds = new[] { r1, r2 },
            Title = "Claim Accepted",
            Body = "Accepted"
        });

        var evt = NotificationOutboxEvent.Create(NotificationEventType.ClaimAccepted, json, "dedup-w-1", now, maxAttempts: 3);
        var repo = new InMemoryWorkerRepo([evt]);
        var failing = new HashSet<Guid> { r2 };
        var dispatcher = new SelectiveEmailDispatcher(failing);
        var worker = new NotificationOutboxWorkerService(repo, dispatcher, clock);

        // 1. First run: r1 succeeds, r2 fails -> retried (1m backoff), r1 logged as Succeeded
        var batch1 = await worker.DispatchPendingAsync();
        Assert.Equal(0, batch1.ProcessedCount);
        Assert.Equal(1, batch1.RetriedCount);
        Assert.Equal(OutboxEventStatus.Pending, evt.Status);
        Assert.Equal(now.AddMinutes(1), evt.NextAttemptAtUtc);
        Assert.Equal(2, dispatcher.DispatchedTo.Count);

        // 2. Before NextAttemptAtUtc -> nothing processed
        var early = await worker.DispatchPendingAsync();
        Assert.Equal(0, early.ProcessedCount);
        Assert.Equal(0, early.RetriedCount);

        // 3. Advance clock past backoff, clear transient failure for r2 -> r1 skipped as duplicate, r2 delivered -> Processed!
        clock.CurrentUtcNow = now.AddMinutes(2);
        failing.Clear();
        dispatcher.DispatchedTo.Clear();

        var batch2 = await worker.DispatchPendingAsync();
        Assert.Equal(1, batch2.ProcessedCount);
        Assert.Equal(1, batch2.SkippedDuplicatesCount);
        Assert.Single(dispatcher.DispatchedTo);
        Assert.Equal(r2, dispatcher.DispatchedTo[0]);
        Assert.Equal(OutboxEventStatus.Processed, evt.Status);

        // 4. Exhausting MaxAttempts dead-letters permanently failing event
        var deadEvt = NotificationOutboxEvent.Create(NotificationEventType.ClaimRejected, json, "dedup-w-2", clock.CurrentUtcNow, maxAttempts: 2);
        var repo2 = new InMemoryWorkerRepo([deadEvt]);
        var alwaysFail = new SelectiveEmailDispatcher([r1, r2]);
        var worker2 = new NotificationOutboxWorkerService(repo2, alwaysFail, clock);

        await worker2.DispatchPendingAsync();
        clock.CurrentUtcNow = clock.CurrentUtcNow.AddMinutes(5);
        var finalBatch = await worker2.DispatchPendingAsync();
        Assert.Equal(1, finalBatch.DeadLetteredCount);
        Assert.Equal(OutboxEventStatus.DeadLettered, deadEvt.Status);
    }
}
