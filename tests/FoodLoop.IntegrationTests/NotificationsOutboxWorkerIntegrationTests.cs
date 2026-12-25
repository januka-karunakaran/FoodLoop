using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotificationsOutboxWorkerIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class StubEmailLookup(Dictionary<Guid, string> emails) : IUserEmailLookup
    {
        public Task<string?> GetEmailByAccountIdAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(emails.TryGetValue(accountId, out var e) ? e : null);
    }

    private sealed class FlakyTransport(HashSet<string> failOnceEmails) : INotificationEmailTransport
    {
        public List<string> DeliveredTo { get; } = [];

        public Task SendAsync(NotificationEmailMessage message, CancellationToken cancellationToken)
        {
            if (failOnceEmails.Remove(message.ToAddress))
            {
                throw new InvalidOperationException("Transient SMTP error");
            }

            DeliveredTo.Add(message.ToAddress);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task OutboxWorker_HandlesTransientFailure_AndPreventsDuplicateDeliveryAcrossRuns()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var emails = new Dictionary<Guid, string>
        {
            [user1] = $"w1-{Guid.NewGuid():N}@foodloop.lk",
            [user2] = $"w2-{Guid.NewGuid():N}@foodloop.lk"
        };
        var transport = new FlakyTransport([emails[user2]]);

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IUserEmailLookup>();
                    services.AddSingleton<IUserEmailLookup>(new StubEmailLookup(emails));
                    services.RemoveAll<INotificationEmailTransport>();
                    services.AddSingleton<INotificationEmailTransport>(transport);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.MigrateAsync();
        }

        var dedupKey = $"worker-int-{Guid.NewGuid():N}";

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var publisher = scope.ServiceProvider.GetRequiredService<INotificationEventPublisher>();
                await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.ClaimAccepted,
                    [user1, user2],
                    "Claim Accepted",
                    "Ready for pickup",
                    DeduplicationKey: dedupKey), CancellationToken.None);

                var worker = scope.ServiceProvider.GetRequiredService<INotificationOutboxWorkerService>();

                // 1. First run: user1 succeeds, user2 fails -> RetriedCount == 1
                var run1 = await worker.DispatchPendingAsync();
                Assert.Equal(1, run1.RetriedCount);
                Assert.Single(transport.DeliveredTo);

                // Make NextAttemptAtUtc immediate for retry test
                var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
                await db.NotificationOutboxEvents
                    .Where(o => o.DeduplicationKey == dedupKey)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.NextAttemptAtUtc, DateTimeOffset.UtcNow.AddSeconds(-1)));

                // 2. Second run: user1 skipped as already delivered, user2 succeeds -> ProcessedCount == 1
                var run2 = await worker.DispatchPendingAsync();
                Assert.Equal(1, run2.ProcessedCount);
                Assert.Equal(1, run2.SkippedDuplicatesCount);
                Assert.Equal(2, transport.DeliveredTo.Count);

                // 3. Third run: nothing pending
                var run3 = await worker.DispatchPendingAsync();
                Assert.Equal(0, run3.ProcessedCount);
                Assert.Equal(2, transport.DeliveredTo.Count);
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var evtIds = await db.NotificationOutboxEvents
                .Where(o => o.DeduplicationKey == dedupKey)
                .Select(o => o.Id)
                .ToListAsync();
            if (evtIds.Count > 0)
            {
                await db.NotificationDeliveryLogs.Where(l => evtIds.Contains(l.OutboxEventId)).ExecuteDeleteAsync();
                await db.NotificationOutboxEvents.Where(o => evtIds.Contains(o.Id)).ExecuteDeleteAsync();
            }
            await db.NotificationMessages.Where(m => m.RecipientAccountId == user1 || m.RecipientAccountId == user2).ExecuteDeleteAsync();
        }
    }
}
