using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class HangfireDurableSchedulerIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task HangfireDashboard_IsNeverPublic_AllowsAdminOnly_AndPersistsJobsInPostgres()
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
        }

        // 1. Anonymous request to /hangfire -> never 200 OK (401/403)
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var anonResp = await anonClient.GetAsync("/hangfire");
        Assert.NotEqual(HttpStatusCode.OK, anonResp.StatusCode);
        Assert.True(anonResp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);

        // 2. Authenticated Donor -> 403 Forbidden (never public)
        using var donorClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"hf-don-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
        var donorResp = await donorClient.GetAsync("/hangfire");
        Assert.Equal(HttpStatusCode.Forbidden, donorResp.StatusCode);

        // 3. Authenticated Administrator -> 200 OK (or redirect to /hangfire/)
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var adminEmail = $"hf-admin-{Guid.NewGuid():N}@foodloop.lk";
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

        var adminResp = await adminClient.GetAsync("/hangfire");
        Assert.True(
            adminResp.StatusCode is HttpStatusCode.OK or HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect,
            $"Expected 200/301/302 for admin Hangfire dashboard, got {(int)adminResp.StatusCode}.");

        // 4. Durable PostgreSQL job enqueue succeeds
        using (var scope = factory.Services.CreateScope())
        {
            var bgClient = scope.ServiceProvider.GetRequiredService<IBackgroundJobClient>();
            var jobId = bgClient.Schedule(() => Console.WriteLine("FoodLoop durable scheduler probe"), TimeSpan.FromMinutes(30));
            Assert.False(string.IsNullOrWhiteSpace(jobId));
            bgClient.Delete(jobId);
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Hangfire User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
