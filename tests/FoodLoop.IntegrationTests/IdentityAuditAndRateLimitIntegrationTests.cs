using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentityAuditAndRateLimitIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task AuthLifecycle_ShouldPersistPrivacySafeAuditEventsWithoutSecrets()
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

        using var client = factory.CreateClient();
        var email = $"audit.{Guid.NewGuid():N}@foodloop.lk";
        const string password = "AuditStrongPassword!2026";

        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Audit Test Donor",
            password,
            role = PlatformRole.Donor
        });
        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = sender.Tokens[email] });

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        var loginBody = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = loginBody.GetProperty("accessToken").GetString()!;
        var refreshToken = loginBody.GetProperty("refreshToken").GetString()!;
        var accountId = loginBody.GetProperty("accountId").GetGuid();

        var refreshResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);

        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout"))
        {
            logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var logoutResp = await client.SendAsync(logoutReq);
            Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);
        }

        await using var dbContext = fixture.CreateIdentityDbContext();
        var events = await dbContext.AuthAuditEvents
            .AsNoTracking()
            .Where(e => e.UserAccountId == accountId)
            .ToListAsync();

        Assert.Contains(events, e => e.EventType == "RegistrationAccepted");
        Assert.Contains(events, e => e.EventType == "LoginSucceeded");
        Assert.Contains(events, e => e.EventType == "RefreshRotated");
        Assert.Contains(events, e => e.EventType == "SessionLoggedOut");

        foreach (var evt in events)
        {
            var serialized = $"{evt.EventType}|{evt.EmailMasked}|{evt.Outcome}|{evt.DetailCode}";
            Assert.DoesNotContain(password, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(accessToken, serialized, StringComparison.Ordinal);
            Assert.DoesNotContain(refreshToken, serialized, StringComparison.Ordinal);
            if (evt.EmailMasked is not null)
            {
                Assert.DoesNotContain(email, evt.EmailMasked, StringComparison.Ordinal);
            }
        }
    }
}
