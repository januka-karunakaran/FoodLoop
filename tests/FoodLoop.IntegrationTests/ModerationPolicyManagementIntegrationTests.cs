using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ModerationPolicyManagementIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task AdminPolicyEndpoints_DenyUnauthorizedEdits_ValidateBounds_AndAuditChanges()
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
            await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<PickupDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<ModerationDbContext>().Database.MigrateAsync();
        }

        using var anonClient = factory.CreateClient();
        using var donorClient = factory.CreateClient();
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"mpol-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

        using var adminClient = factory.CreateClient();
        var adminEmail = $"mpol-admin-{Guid.NewGuid():N}@foodloop.lk";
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

        try
        {
            // 1. Unauthenticated -> 401; non-admin -> 403
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/v1/admin/policies")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.GetAsync("/api/v1/admin/policies")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.PutAsJsonAsync(
                "/api/v1/admin/policies/claims.max_active_per_recipient",
                new UpdatePlatformPolicyRequest("20", "Unauthorized"))).StatusCode);

            // 2. Admin reads safe defaults -> 200 OK
            var listResp = await adminClient.GetAsync("/api/v1/admin/policies");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var policies = (await listResp.Content.ReadFromJsonAsync<List<PlatformPolicyDto>>())!;
            Assert.Contains(policies, p => p.PolicyKey == "claims.max_active_per_recipient" && p.Value == "10");

            // 3. Invalid bounds rejected -> 400 BadRequest
            Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(
                "/api/v1/admin/policies/claims.max_active_per_recipient",
                new UpdatePlatformPolicyRequest("500", "Too high"))).StatusCode);

            // 4. Valid update -> 200 OK and audit recorded
            var updateResp = await adminClient.PutAsJsonAsync(
                "/api/v1/admin/policies/claims.max_active_per_recipient",
                new UpdatePlatformPolicyRequest("20", "Holiday capacity"));
            Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
            var updated = (await updateResp.Content.ReadFromJsonAsync<PlatformPolicyDto>())!;
            Assert.True(updated.IsOverridden);
            Assert.Equal("20", updated.Value);

            var auditResp = await adminClient.GetAsync("/api/v1/admin/policies/claims.max_active_per_recipient/audit");
            Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
            var audits = (await auditResp.Content.ReadFromJsonAsync<List<PolicyAuditDto>>())!;
            Assert.Contains(audits, a => a.PreviousValue == "10" && a.NewValue == "20" && a.Reason == "Holiday capacity");
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var modDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();
            await modDb.PolicyAuditRecords.ExecuteDeleteAsync();
            await modDb.PlatformPolicySettings.ExecuteDeleteAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Policy User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
