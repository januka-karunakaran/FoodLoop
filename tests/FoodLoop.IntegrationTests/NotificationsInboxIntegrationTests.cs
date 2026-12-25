using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotificationsInboxIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class CapturingSender : IEmailVerificationSender
    {
        public ConcurrentDictionary<string, string> Tokens { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task SendVerificationAsync(
            Guid userAccountId,
            string email,
            string rawToken,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken)
        {
            Tokens[email] = rawToken;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task NotificationsEndpoints_EnforceUserIsolation_AndReadActions()
    {
        var sender = new CapturingSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(sender);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.MigrateAsync();
        }

        using var clientA = factory.CreateClient();
        var emailA = $"ninbox-a-{Guid.NewGuid():N}@foodloop.lk";
        var tokenA = await RegisterVerifyAndLoginAsync(clientA, sender, emailA, PlatformRole.Donor);
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = factory.CreateClient();
        var emailB = $"ninbox-b-{Guid.NewGuid():N}@foodloop.lk";
        var tokenB = await RegisterVerifyAndLoginAsync(clientB, sender, emailB, PlatformRole.RecipientOrganization);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        Guid userAId, userBId;
        using (var scope = factory.Services.CreateScope())
        {
            var idDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            userAId = (await idDb.UserAccounts.SingleAsync(u => u.Email == emailA)).Id;
            userBId = (await idDb.UserAccounts.SingleAsync(u => u.Email == emailB)).Id;
        }

        var dedupPrefix = $"ninbox-{Guid.NewGuid():N}";

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var publisher = scope.ServiceProvider.GetRequiredService<INotificationEventPublisher>();
                await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.ClaimAccepted, [userAId], "A1", "Msg 1", DeduplicationKey: $"{dedupPrefix}-1"), CancellationToken.None);
                await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.PickupScheduled, [userAId], "A2", "Msg 2", DeduplicationKey: $"{dedupPrefix}-2"), CancellationToken.None);
                await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.ClaimSubmitted, [userBId], "B1", "Msg B", DeduplicationKey: $"{dedupPrefix}-3"), CancellationToken.None);
            }

            // 1. User A sees only their 2 notifications
            var inboxResp = await clientA.GetAsync("/api/v1/notifications");
            Assert.Equal(HttpStatusCode.OK, inboxResp.StatusCode);
            var inboxA = (await inboxResp.Content.ReadFromJsonAsync<PagedNotificationsResponse>())!;
            Assert.Equal(2, inboxA.TotalCount);
            Assert.Equal(2, inboxA.UnreadCount);

            var firstId = inboxA.Items[0].Id;

            // 2. User B cannot mark User A's notification read -> 403 Forbidden
            Assert.Equal(HttpStatusCode.Forbidden, (await clientB.PostAsync($"/api/v1/notifications/{firstId}/read", null)).StatusCode);

            // 3. User A marks first read -> 200 OK; unreadOnly=true returns 1
            var readResp = await clientA.PostAsync($"/api/v1/notifications/{firstId}/read", null);
            Assert.Equal(HttpStatusCode.OK, readResp.StatusCode);
            Assert.True((await readResp.Content.ReadFromJsonAsync<NotificationItemDto>())!.IsRead);

            var unreadA = (await (await clientA.GetAsync("/api/v1/notifications?unreadOnly=true"))
                .Content.ReadFromJsonAsync<PagedNotificationsResponse>())!;
            Assert.Equal(1, unreadA.TotalCount);
            Assert.Equal(1, unreadA.UnreadCount);

            // 4. User A marks all read -> 200 OK (1 marked), User B still has 1 unread
            var markAll = (await (await clientA.PostAsync("/api/v1/notifications/read-all", null))
                .Content.ReadFromJsonAsync<MarkAllNotificationsReadResponse>())!;
            Assert.Equal(1, markAll.MarkedCount);

            var inboxB = (await (await clientB.GetAsync("/api/v1/notifications"))
                .Content.ReadFromJsonAsync<PagedNotificationsResponse>())!;
            Assert.Equal(1, inboxB.UnreadCount);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await db.NotificationMessages.Where(m => m.RecipientAccountId == userAId || m.RecipientAccountId == userBId).ExecuteDeleteAsync();
            await db.NotificationOutboxEvents.Where(o => o.DeduplicationKey != null && o.DeduplicationKey.StartsWith(dedupPrefix)).ExecuteDeleteAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Inbox User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
