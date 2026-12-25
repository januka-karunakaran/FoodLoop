using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsModelAndContractTests
{
    private sealed class InMemoryNotificationRepo : INotificationRepository
    {
        public List<NotificationMessage> Saved { get; } = [];
        public List<NotificationOutboxEvent> Outbox { get; } = [];

        public Task AddWithOutboxTransactionAsync(
            IReadOnlyList<NotificationMessage> messages,
            NotificationOutboxEvent outboxEvent,
            CancellationToken cancellationToken)
        {
            Saved.AddRange(messages);
            Outbox.Add(outboxEvent);
            return Task.CompletedTask;
        }

        public Task<(IReadOnlyList<NotificationMessage> Items, int TotalCount, int UnreadCount)> GetPagedForRecipientAsync(Guid recipientAccountId, bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<NotificationMessage>, int, int)>(([], 0, 0));

        public Task<FoodLoop.SharedKernel.Result<NotificationMessage>> MarkAsReadAsync(Guid recipientAccountId, Guid notificationId, DateTimeOffset utcNow, CancellationToken cancellationToken)
            => Task.FromResult(FoodLoop.SharedKernel.Result.Failure<NotificationMessage>(new FoodLoop.SharedKernel.Error("notifications.not_found", "Not found")));

        public Task<int> MarkAllAsReadAsync(Guid recipientAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<bool> ExistsOutboxByDeduplicationKeyAsync(string deduplicationKey, CancellationToken cancellationToken)
            => Task.FromResult(Outbox.Any(o => o.DeduplicationKey == deduplicationKey));
    }

    [Fact]
    public async Task NotificationEventPublisher_ValidatesRecipients_Deduplicates_AndEnforcesMandatoryPolicy()
    {
        var repo = new InMemoryNotificationRepo();
        var publisher = new NotificationEventPublisher(repo, TimeProvider.System);
        var r1 = Guid.NewGuid();
        var r2 = Guid.NewGuid();

        // 1. Empty recipient list -> notifications.no_recipients
        var empty = await publisher.PublishAsync(
            new NotificationEventPayload(NotificationEventType.ClaimSubmitted, [], "Title", "Body"),
            CancellationToken.None);
        Assert.True(empty.IsFailure);
        Assert.Equal("notifications.no_recipients", empty.Error.Code);

        // 2. Empty GUID in recipients -> notifications.invalid_recipient
        var emptyGuid = await publisher.PublishAsync(
            new NotificationEventPayload(NotificationEventType.ClaimSubmitted, [r1, Guid.Empty], "Title", "Body"),
            CancellationToken.None);
        Assert.True(emptyGuid.IsFailure);
        Assert.Equal("notifications.invalid_recipient", emptyGuid.Error.Code);

        // 3. Duplicate recipients are deduplicated; mandatory policy applied for ClaimAccepted
        var ok = await publisher.PublishAsync(
            new NotificationEventPayload(
                NotificationEventType.ClaimAccepted,
                [r1, r2, r1],
                "Claim Accepted",
                "Your claim was accepted.",
                "Claim",
                Guid.NewGuid(),
                IsMandatory: false,
                DeduplicationKey: "claim-accepted-1"),
            CancellationToken.None);

        Assert.True(ok.IsSuccess);
        Assert.Equal(2, ok.Value);
        Assert.Equal(2, repo.Saved.Count);
        Assert.All(repo.Saved, m => Assert.True(m.IsMandatory));
    }
}
