using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsInboxAndIsolationTests
{
    private sealed class InMemoryInboxRepo(List<NotificationMessage> store) : INotificationRepository
    {
        public Task AddWithOutboxTransactionAsync(IReadOnlyList<NotificationMessage> messages, NotificationOutboxEvent outboxEvent, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task<(IReadOnlyList<NotificationMessage> Items, int TotalCount, int UnreadCount)> GetPagedForRecipientAsync(
            Guid recipientAccountId,
            bool? unreadOnly,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            var mine = store.Where(m => m.RecipientAccountId == recipientAccountId).ToList();
            var unread = mine.Count(m => !m.IsRead);
            var filtered = unreadOnly == true ? mine.Where(m => !m.IsRead).ToList() : mine;
            return Task.FromResult<(IReadOnlyList<NotificationMessage>, int, int)>(
                (filtered.OrderByDescending(m => m.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToList(), filtered.Count, unread));
        }

        public Task<Result<NotificationMessage>> MarkAsReadAsync(
            Guid recipientAccountId,
            Guid notificationId,
            DateTimeOffset utcNow,
            CancellationToken cancellationToken)
        {
            var msg = store.FirstOrDefault(m => m.Id == notificationId);
            if (msg is null) return Task.FromResult(Result.Failure<NotificationMessage>(new Error("notifications.not_found", "Not found.")));
            if (msg.RecipientAccountId != recipientAccountId) return Task.FromResult(Result.Failure<NotificationMessage>(new Error("notifications.forbidden", "Forbidden.")));
            msg.MarkAsRead(utcNow);
            return Task.FromResult(Result.Success(msg));
        }

        public Task<int> MarkAllAsReadAsync(Guid recipientAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            var count = 0;
            foreach (var m in store.Where(m => m.RecipientAccountId == recipientAccountId && !m.IsRead))
            {
                m.MarkAsRead(utcNow);
                count++;
            }
            return Task.FromResult(count);
        }

        public Task<bool> ExistsOutboxByDeduplicationKeyAsync(string deduplicationKey, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    [Fact]
    public async Task NotificationInbox_EnforcesUserIsolation_UnreadCounts_AndScopedReadActions()
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        var m1 = NotificationMessage.Create(userA, NotificationEventType.ClaimAccepted, "A1", "Body", null, null, true, null, now).Value;
        var m2 = NotificationMessage.Create(userA, NotificationEventType.PickupScheduled, "A2", "Body", null, null, false, null, now.AddMinutes(1)).Value;
        var mB = NotificationMessage.Create(userB, NotificationEventType.ClaimAccepted, "B1", "Body", null, null, true, null, now.AddMinutes(2)).Value;

        var service = new NotificationQueryService(new InMemoryInboxRepo([m1, m2, mB]), TimeProvider.System);

        // 1. User A sees only their 2 notifications
        var inboxA = await service.GetInboxAsync(userA, null, 1, 20, CancellationToken.None);
        Assert.True(inboxA.IsSuccess);
        Assert.Equal(2, inboxA.Value.TotalCount);
        Assert.Equal(2, inboxA.Value.UnreadCount);

        // 2. User B cannot mark User A's notification as read -> notifications.forbidden
        var crossRead = await service.MarkAsReadAsync(userB, m1.Id, CancellationToken.None);
        Assert.True(crossRead.IsFailure);
        Assert.Equal("notifications.forbidden", crossRead.Error.Code);

        // 3. User A marks m1 read -> unreadCount becomes 1
        var readOk = await service.MarkAsReadAsync(userA, m1.Id, CancellationToken.None);
        Assert.True(readOk.IsSuccess);
        Assert.True(readOk.Value.IsRead);

        var unreadOnlyA = await service.GetInboxAsync(userA, true, 1, 20, CancellationToken.None);
        Assert.Equal(1, unreadOnlyA.Value.TotalCount);
        Assert.Equal(m2.Id, unreadOnlyA.Value.Items[0].Id);

        // 4. Mark all read for User A -> marks remaining 1, leaves User B untouched
        var markAll = await service.MarkAllAsReadAsync(userA, CancellationToken.None);
        Assert.Equal(1, markAll.Value.MarkedCount);
        Assert.False(mB.IsRead);
    }
}
