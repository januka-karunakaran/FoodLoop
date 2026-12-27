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
public sealed class NotificationsDeliveryObservabilityIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task NotificationObservabilityMetrics_ReflectAllEventTypesAndDispatchOutcomes()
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

        using var userClient = factory.CreateClient();
        var userEmail = $"nobs-user-{Guid.NewGuid():N}@foodloop.lk";
        var userToken = await RegisterVerifyAndLoginAsync(userClient, sender, userEmail, PlatformRole.Donor);
        userClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userToken);

        using var adminClient = factory.CreateClient();
        var adminEmail = $"nobs-admin-{Guid.NewGuid():N}@foodloop.lk";
        await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts
                .Where(u => u.Email == adminEmail)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
        }
        var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
        var adminToken = (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            userId = (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts.SingleAsync(u => u.Email == userEmail)).Id;
        }

        var dedupPrefix = $"nobs-{Guid.NewGuid():N}";

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var publisher = scope.ServiceProvider.GetRequiredService<INotificationEventPublisher>();
                foreach (var evt in new[]
                {
                    NotificationEventType.ClaimSubmitted,
                    NotificationEventType.ClaimAccepted,
                    NotificationEventType.PickupScheduled,
                    NotificationEventType.HandoverCompleted,
                    NotificationEventType.IssueReported
                })
                {
                    var rendered = NotificationTemplateCatalog.Render(evt, "Test Batch");
                    await publisher.PublishAsync(new NotificationEventPayload(
                        evt,
                        [userId],
                        rendered.Title,
                        rendered.Body,
                        DeduplicationKey: $"{dedupPrefix}-{evt}"), CancellationToken.None);
                }

                var worker = scope.ServiceProvider.GetRequiredService<INotificationOutboxWorkerService>();
                var batch = await worker.DispatchPendingAsync(batchSize: 50);
                Assert.True(batch.ProcessedCount >= 5);
            }

            // Non-admin denied -> 403 Forbidden
            Assert.Equal(HttpStatusCode.Forbidden, (await userClient.GetAsync("/api/v1/admin/notifications/metrics")).StatusCode);

            // Admin reads delivery observability metrics -> 200 OK
            var metricsResp = await adminClient.GetAsync("/api/v1/admin/notifications/metrics");
            Assert.Equal(HttpStatusCode.OK, metricsResp.StatusCode);
            var metrics = (await metricsResp.Content.ReadFromJsonAsync<NotificationDeliveryMetricsDto>())!;
            Assert.True(metrics.TotalMessagesCount >= 5);
            Assert.True(metrics.ProcessedOutboxCount >= 5);
            Assert.True(metrics.SucceededDeliveriesCount >= 5);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            var evtIds = await db.NotificationOutboxEvents
                .Where(o => o.DeduplicationKey != null && o.DeduplicationKey.StartsWith(dedupPrefix))
                .Select(o => o.Id)
                .ToListAsync();
            if (evtIds.Count > 0)
            {
                await db.NotificationDeliveryLogs.Where(l => evtIds.Contains(l.OutboxEventId)).ExecuteDeleteAsync();
                await db.NotificationOutboxEvents.Where(o => evtIds.Contains(o.Id)).ExecuteDeleteAsync();
            }
            await db.NotificationMessages.Where(m => m.RecipientAccountId == userId).ExecuteDeleteAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Obs User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
