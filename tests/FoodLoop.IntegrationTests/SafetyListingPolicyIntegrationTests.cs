using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class SafetyListingPolicyIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task AdminListingPolicyEndpoints_ShouldEnforceAdminAccess_AndPersistRules()
    {
        var sender = new CapturingSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(sender);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
        }

        try
        {
            // Non-admin user cannot access admin safety policy endpoints
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"slp-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.GetAsync("/api/v1/admin/safety/listing-policies")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.PutAsJsonAsync(
                "/api/v1/admin/safety/listing-policies/categories/PREPARED_MEALS",
                new UpsertCategoryListingPolicyRequest(false, null, "Blocked"))).StatusCode);

            // Admin user updates settings and category rules
            using var adminClient = factory.CreateClient();
            var adminEmail = $"slp-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await identityDb.UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }
            var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!);

            var settingsResp = await adminClient.PutAsJsonAsync(
                "/api/v1/admin/safety/listing-policies/settings",
                new UpdateSafetyPolicySettingsRequest(true));
            Assert.Equal(HttpStatusCode.OK, settingsResp.StatusCode);

            var ruleResp = await adminClient.PutAsJsonAsync(
                "/api/v1/admin/safety/listing-policies/categories/DAIRY_CHILLED",
                new UpsertCategoryListingPolicyRequest(true, "raw milk, unpasteurized", null));
            Assert.Equal(HttpStatusCode.OK, ruleResp.StatusCode);

            var getResp = await adminClient.GetAsync("/api/v1/admin/safety/listing-policies");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            var policies = (await getResp.Content.ReadFromJsonAsync<SafetyListingPoliciesResponse>())!;
            Assert.True(policies.DenyUnconfiguredCategories);
            Assert.Contains(policies.Rules, r => r.CategoryCode == "DAIRY_CHILLED" && r.BlockedKeywordsCsv == "raw milk, unpasteurized");
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var safetyDb = cleanupScope.ServiceProvider.GetRequiredService<SafetyDbContext>();
            await safetyDb.ListingPolicyRules.ExecuteDeleteAsync();
            await safetyDb.PolicySettings.ExecuteDeleteAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Test User",
            password = "StrongPassword#2026!",
            role
        });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = sender.Tokens[email]
        });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = "StrongPassword#2026!"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var json = await login.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }
}
