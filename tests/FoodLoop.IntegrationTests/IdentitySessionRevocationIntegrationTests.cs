using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentitySessionRevocationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task LogoutAndRevokeAll_ShouldImmediatelyInvalidateAccessAndRefreshTokens()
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
        var email = $"logout.{Guid.NewGuid():N}@foodloop.lk";
        const string password = "StrongPassword!2026";

        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Session Test Donor",
            password,
            role = PlatformRole.Donor
        });

        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = sender.Tokens[email]
        });

        // Login session 1
        var login1 = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        var body1 = await login1.Content.ReadFromJsonAsync<JsonElement>();
        var access1 = body1.GetProperty("accessToken").GetString()!;
        var refresh1 = body1.GetProperty("refreshToken").GetString()!;

        // Login session 2
        var login2 = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        var body2 = await login2.Content.ReadFromJsonAsync<JsonElement>();
        var access2 = body2.GetProperty("accessToken").GetString()!;
        var refresh2 = body2.GetProperty("refreshToken").GetString()!;

        // Session 1 /me succeeds
        using (var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access1);
            var meResp = await client.SendAsync(meReq);
            Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        }

        // Logout session 1
        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout"))
        {
            logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access1);
            var logoutResp = await client.SendAsync(logoutReq);
            Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);
        }

        // Session 1 access token and refresh token are now rejected
        using (var meAfterLogout = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meAfterLogout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access1);
            var resp = await client.SendAsync(meAfterLogout);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        var refresh1AfterLogout = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh1 });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh1AfterLogout.StatusCode);

        // Session 2 is still active until revoke-all-sessions
        using (var revokeAllReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/revoke-all-sessions"))
        {
            revokeAllReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access2);
            var revokeAllResp = await client.SendAsync(revokeAllReq);
            Assert.Equal(HttpStatusCode.NoContent, revokeAllResp.StatusCode);
        }

        // Session 2 access & refresh tokens are now rejected
        using (var meAfterRevokeAll = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meAfterRevokeAll.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access2);
            var resp = await client.SendAsync(meAfterRevokeAll);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        var refresh2AfterRevokeAll = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh2 });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh2AfterRevokeAll.StatusCode);
    }
}
