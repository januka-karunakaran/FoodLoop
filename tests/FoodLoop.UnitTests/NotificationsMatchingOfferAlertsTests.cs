using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsMatchingOfferAlertsTests
{
    private sealed class InMemoryPrefRepo(List<NotificationPreference> prefs) : INotificationPreferenceRepository
    {
        public Task<NotificationPreference?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(prefs.FirstOrDefault(p => p.AccountId == accountId));

        public Task SaveAsync(NotificationPreference preference, bool isNew, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task<IReadOnlyList<NotificationPreference>> ListMatchingSubscribersAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<NotificationPreference>>(prefs.Where(p => p.SavedSearchEnabled).ToList());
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

    [Fact]
    public async Task NotifyMatchingSubscribers_FiltersByCategoryAndRadius_AndExcludesPrivateInformation()
    {
        var now = DateTimeOffset.UtcNow;
        var matchedUser = Guid.NewGuid();
        var wrongCategoryUser = Guid.NewGuid();
        var farUser = Guid.NewGuid();

        var pMatch = NotificationPreference.CreateDefault(matchedUser, now);
        Assert.True(pMatch.Update(true, true, true, "BakeryAndPastry,PreparedMeals", 6.9271, 79.8612, 10d, now).IsSuccess);

        var pWrongCat = NotificationPreference.CreateDefault(wrongCategoryUser, now);
        Assert.True(pWrongCat.Update(true, true, true, "FreshProduce", 6.9271, 79.8612, 10d, now).IsSuccess);

        var pFar = NotificationPreference.CreateDefault(farUser, now);
        Assert.True(pFar.Update(true, true, true, "BakeryAndPastry", 7.2906, 80.6337, 10d, now).IsSuccess); // Kandy (~95km away)

        var notifRepo = new InMemoryNotificationRepo();
        var service = new MatchingOfferAlertService(
            new InMemoryPrefRepo([pMatch, pWrongCat, pFar]),
            notifRepo,
            new NotificationEventPublisher(notifRepo, TimeProvider.System));

        var offer = new PublishedOfferAlertContext(
            Guid.NewGuid(),
            "Evening Bread Loaves",
            "BakeryAndPastry",
            "Colombo",
            6.9319,
            79.8478,
            12m,
            "Loaf");

        var res = await service.NotifyMatchingSubscribersAsync(offer, CancellationToken.None);
        Assert.True(res.IsSuccess);
        Assert.Equal(1, res.Value);
        Assert.Single(notifRepo.Messages);
        Assert.Equal(matchedUser, notifRepo.Messages[0].RecipientAccountId);
        Assert.Equal(NotificationEventType.MatchingOfferPublished, notifRepo.Messages[0].EventType);

        // Verify payload contains public area only and no private street/email/phone
        Assert.Contains("Colombo", notifRepo.Messages[0].Body);
        Assert.DoesNotContain("@", notifRepo.Messages[0].Body);
        Assert.DoesNotContain("+94", notifRepo.Messages[0].Body);

        // Second call for same offer suppresses duplicate
        var dup = await service.NotifyMatchingSubscribersAsync(offer, CancellationToken.None);
        Assert.True(dup.IsSuccess);
        Assert.Equal(0, dup.Value);
    }
}
