using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsReminderSchedulingTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class InMemoryNotificationRepo : INotificationRepository
    {
        public List<NotificationMessage> Messages { get; } = [];
        public List<NotificationOutboxEvent> Outbox { get; } = [];

        public Task AddWithOutboxTransactionAsync(IReadOnlyList<NotificationMessage> messages, NotificationOutboxEvent outboxEvent, CancellationToken cancellationToken)
        {
            Messages.AddRange(messages);
            Outbox.Add(outboxEvent);
            return Task.CompletedTask;
        }

        public Task<(IReadOnlyList<NotificationMessage> Items, int TotalCount, int UnreadCount)> GetPagedForRecipientAsync(Guid recipientAccountId, bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<NotificationMessage>, int, int)>(([], 0, 0));

        public Task<Result<NotificationMessage>> MarkAsReadAsync(Guid recipientAccountId, Guid notificationId, DateTimeOffset utcNow, CancellationToken cancellationToken)
            => Task.FromResult(Result.Failure<NotificationMessage>(new Error("notifications.not_found", "Not found")));

        public Task<int> MarkAllAsReadAsync(Guid recipientAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<bool> ExistsOutboxByDeduplicationKeyAsync(string deduplicationKey, CancellationToken cancellationToken)
            => Task.FromResult(Outbox.Any(o => o.DeduplicationKey == deduplicationKey));
    }

    private sealed class FakeExpirySource(List<PendingExpiryReminder> items) : IExpiryReminderSource
    {
        public Task<IReadOnlyList<PendingExpiryReminder>> GetExpiringReservationsAsync(DateTimeOffset windowStartUtc, DateTimeOffset windowEndUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PendingExpiryReminder>>(
                items.Where(i => i.PickupDeadlineUtc > windowStartUtc && i.PickupDeadlineUtc <= windowEndUtc).ToList());
    }

    private sealed class FakePickupSource(List<PendingPickupReminder> items) : IPickupReminderSource
    {
        public Task<IReadOnlyList<PendingPickupReminder>> GetUpcomingPickupsAsync(DateTimeOffset windowStartUtc, DateTimeOffset windowEndUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PendingPickupReminder>>(
                items.Where(i => i.ScheduledStartUtc > windowStartUtc && i.ScheduledStartUtc <= windowEndUtc).ToList());
    }

    private sealed class FakeMemberReader(Guid orgId, List<Guid> members) : IOrganizationMemberAccountReader
    {
        public Task<IReadOnlyList<Guid>> GetActiveMemberAccountIdsAsync(Guid organizationId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>(organizationId == orgId ? members : []);
    }

    [Fact]
    public async Task ReminderService_RespectsDeterministicClock_AndSuppressesDuplicateReminders()
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var orgId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var collectorId = Guid.NewGuid();

        var dueExpiry = new PendingExpiryReminder(Guid.NewGuid(), Guid.NewGuid(), orgId, now.AddMinutes(20));
        var futureExpiry = new PendingExpiryReminder(Guid.NewGuid(), Guid.NewGuid(), orgId, now.AddMinutes(50));
        var duePickup = new PendingPickupReminder(Guid.NewGuid(), dueExpiry.ClaimId, dueExpiry.OfferId, orgId, collectorId, now.AddMinutes(15));

        var repo = new InMemoryNotificationRepo();
        var publisher = new NotificationEventPublisher(repo, clock);
        var service = new NotificationReminderService(
            repo,
            publisher,
            clock,
            new FakeExpirySource([dueExpiry, futureExpiry]),
            new FakePickupSource([duePickup]),
            new FakeMemberReader(orgId, [memberId]));

        // 1. First run at 12:00: sends 1 expiry + 1 pickup reminder; futureExpiry (12:50) not yet due
        var run1 = await service.SendDueRemindersAsync(30, 30, CancellationToken.None);
        Assert.Equal(1, run1.ExpiryRemindersSent);
        Assert.Equal(1, run1.PickupRemindersSent);
        Assert.Equal(0, run1.DuplicatesSuppressed);

        // 2. Second run at 12:05: suppresses both already-sent reminders
        clock.CurrentUtcNow = now.AddMinutes(5);
        var run2 = await service.SendDueRemindersAsync(30, 30, CancellationToken.None);
        Assert.Equal(0, run2.ExpiryRemindersSent);
        Assert.Equal(0, run2.PickupRemindersSent);
        Assert.Equal(2, run2.DuplicatesSuppressed);

        // 3. Advance clock to 12:25 -> futureExpiry (12:50) enters 30m window
        clock.CurrentUtcNow = now.AddMinutes(25);
        var run3 = await service.SendDueRemindersAsync(30, 30, CancellationToken.None);
        Assert.Equal(1, run3.ExpiryRemindersSent);
    }
}
