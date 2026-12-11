using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentityRefreshIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task RefreshRotation_ShouldIssueNewTokensAndRevokeFamilyOnTokenReuse()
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
        var email = $"refresh.{Guid.NewGuid():N}@foodloop.lk";
        const string password = "StrongPassword!2026";

        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Refresh Test Donor",
            password,
            role = PlatformRole.Donor
        });

        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = sender.Tokens[email]
        });

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var loginBody = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
        var firstAccess = loginBody.GetProperty("accessToken").GetString();
        var firstRefresh = loginBody.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(firstAccess));
        Assert.False(string.IsNullOrWhiteSpace(firstRefresh));

        // Rotate refresh token
        var refreshResponse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = firstRefresh
        });
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);

        var refreshBody = await refreshResponse.Content.ReadFromJsonAsync<JsonElement>();
        var secondRefresh = refreshBody.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(secondRefresh));
        Assert.NotEqual(firstRefresh, secondRefresh);

        // Reuse the old (first) refresh token -> 401 AND revokes the entire family
        var reuseResponse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = firstRefresh
        });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);

        // The second refresh token in the same family must now also be revoked
        var revokedSecondResponse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = secondRefresh
        });
        Assert.Equal(HttpStatusCode.Unauthorized, revokedSecondResponse.StatusCode);
    }
}
