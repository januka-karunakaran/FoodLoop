using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class NotificationsOutboxTransactionalTests
{
    private sealed class FailingTransactionalRepo(bool shouldThrow) : INotificationRepository
    {
        public List<NotificationMessage> CommittedMessages { get; } = [];
        public List<NotificationOutboxEvent> CommittedOutbox { get; } = [];

        public Task AddWithOutboxTransactionAsync(
            IReadOnlyList<NotificationMessage> messages,
            NotificationOutboxEvent outboxEvent,
            CancellationToken cancellationToken)
        {
            if (shouldThrow)
            {
                // Simulates DB transaction rollback: neither messages nor outbox are persisted.
                throw new InvalidOperationException("Simulated outbox write failure.");
            }

            CommittedMessages.AddRange(messages);
            CommittedOutbox.Add(outboxEvent);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task PublishAsync_PersistsOutboxForAllWorkflowEvents_AndRollsBackOnFailure()
    {
        var failingRepo = new FailingTransactionalRepo(shouldThrow: true);
        var failingPublisher = new NotificationEventPublisher(failingRepo, TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() => failingPublisher.PublishAsync(
            new NotificationEventPayload(
                NotificationEventType.ClaimAccepted,
                [Guid.NewGuid()],
                "Claim Accepted",
                "Your claim was accepted.",
                "Claim",
                Guid.NewGuid()),
            CancellationToken.None));

        Assert.Empty(failingRepo.CommittedMessages);
        Assert.Empty(failingRepo.CommittedOutbox);

        var okRepo = new FailingTransactionalRepo(shouldThrow: false);
        var okPublisher = new NotificationEventPublisher(okRepo, TimeProvider.System);

        foreach (var evt in new[]
        {
            NotificationEventType.ClaimAccepted,
            NotificationEventType.PickupScheduled,
            NotificationEventType.ModerationActionTaken,
            NotificationEventType.ReservationExpired
        })
        {
            var res = await okPublisher.PublishAsync(
                new NotificationEventPayload(evt, [Guid.NewGuid()], $"Event {evt}", "Body", "Ref", Guid.NewGuid()),
                CancellationToken.None);
            Assert.True(res.IsSuccess);
        }

        Assert.Equal(4, okRepo.CommittedMessages.Count);
        Assert.Equal(4, okRepo.CommittedOutbox.Count);
        Assert.All(okRepo.CommittedOutbox, o => Assert.Equal(OutboxEventStatus.Pending, o.Status));
    }
}
