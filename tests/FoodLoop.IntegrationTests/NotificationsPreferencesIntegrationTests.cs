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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotificationsPreferencesIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task NotificationPreferencesEndpoints_PersistSavedSearchAndOptOutSettings()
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

        using var client = factory.CreateClient();
        var email = $"npref-{Guid.NewGuid():N}@foodloop.lk";
        var token = await RegisterVerifyAndLoginAsync(client, sender, email, PlatformRole.RecipientOrganization);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Guid accountId;
        using (var scope = factory.Services.CreateScope())
        {
            accountId = (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts.SingleAsync(u => u.Email == email)).Id;
        }

        try
        {
            var initial = (await (await client.GetAsync("/api/v1/notifications/preferences"))
                .Content.ReadFromJsonAsync<NotificationPreferencesDto>())!;
            Assert.True(initial.EmailOptIn);
            Assert.False(initial.SavedSearchEnabled);

            var bad = await client.PutAsJsonAsync(
                "/api/v1/notifications/preferences",
                new UpdateNotificationPreferencesRequest(false, true, true, "BakeryAndPastry", 6.9271, 79.8612, 999d));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            var updatedResp = await client.PutAsJsonAsync(
                "/api/v1/notifications/preferences",
                new UpdateNotificationPreferencesRequest(false, true, true, "BakeryAndPastry", 6.9271, 79.8612, 12d));
            Assert.Equal(HttpStatusCode.OK, updatedResp.StatusCode);
            var updated = (await updatedResp.Content.ReadFromJsonAsync<NotificationPreferencesDto>())!;
            Assert.False(updated.EmailOptIn);
            Assert.True(updated.SavedSearchEnabled);
            Assert.Equal("BakeryAndPastry", updated.SavedCategoryFilter);
            Assert.Equal(12d, updated.SavedRadiusKm);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await db.NotificationPreferences.Where(p => p.AccountId == accountId).ExecuteDeleteAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Pref User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
