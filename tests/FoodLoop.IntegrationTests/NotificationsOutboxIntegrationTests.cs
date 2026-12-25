using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotificationsOutboxIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task TransactionalOutbox_PersistsClaimPickupModerationExpiryEvents_AndRollsBackOnDuplicateKey()
    {
        await using var factory = new FoodLoopApiFactory(fixture);

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.MigrateAsync();
        }

        var recipientId = Guid.NewGuid();
        var dedupKey = $"outbox-int-{Guid.NewGuid():N}";

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var publisher = scope.ServiceProvider.GetRequiredService<INotificationEventPublisher>();

                foreach (var evt in new[]
                {
                    NotificationEventType.ClaimAccepted,
                    NotificationEventType.PickupScheduled,
                    NotificationEventType.ModerationActionTaken,
                    NotificationEventType.ReservationExpired
                })
                {
                    var res = await publisher.PublishAsync(
                        new NotificationEventPayload(
                            evt,
                            [recipientId],
                            $"Title {evt}",
                            $"Body {evt}",
                            "Workflow",
                            Guid.NewGuid(),
                            DeduplicationKey: $"{dedupKey}-{evt}"),
                        CancellationToken.None);
                    Assert.True(res.IsSuccess);
                }

                // Duplicate deduplication key triggers unique index violation -> entire transaction rolls back
                await Assert.ThrowsAsync<DbUpdateException>(() => publisher.PublishAsync(
                    new NotificationEventPayload(
                        NotificationEventType.ClaimAccepted,
                        [recipientId, Guid.NewGuid()],
                        "Duplicate",
                        "Should roll back",
                        "Workflow",
                        Guid.NewGuid(),
                        DeduplicationKey: $"{dedupKey}-ClaimAccepted"),
                    CancellationToken.None));
            }

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
                var messages = await db.NotificationMessages.AsNoTracking()
                    .Where(m => m.RecipientAccountId == recipientId)
                    .ToListAsync();
                var outbox = await db.NotificationOutboxEvents.AsNoTracking()
                    .Where(o => o.DeduplicationKey != null && o.DeduplicationKey.StartsWith(dedupKey))
                    .ToListAsync();

                Assert.Equal(4, messages.Count);
                Assert.Equal(4, outbox.Count);
                Assert.All(outbox, o => Assert.Equal(OutboxEventStatus.Pending, o.Status));
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await db.NotificationMessages.Where(m => m.RecipientAccountId == recipientId).ExecuteDeleteAsync();
            await db.NotificationOutboxEvents.Where(o => o.DeduplicationKey != null && o.DeduplicationKey.StartsWith(dedupKey)).ExecuteDeleteAsync();
        }
    }
}
