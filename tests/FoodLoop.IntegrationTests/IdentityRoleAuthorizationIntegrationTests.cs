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
public sealed class IdentityRoleAuthorizationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task RoleEndpoints_ShouldEnforceRoleIsolationAndDenyCrossRoleAccess()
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
        var donorEmail = $"donor.role.{Guid.NewGuid():N}@foodloop.lk";
        var recipientEmail = $"recipient.role.{Guid.NewGuid():N}@foodloop.lk";
        const string password = "StrongPassword!2026";

        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = donorEmail,
            fullName = "Role Donor",
            password,
            role = PlatformRole.Donor
        });
        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = sender.Tokens[donorEmail] });
        var donorLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = donorEmail, password });
        var donorToken = (await donorLogin.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;

        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = recipientEmail,
            fullName = "Role Recipient",
            password,
            role = PlatformRole.RecipientOrganization
        });
        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = sender.Tokens[recipientEmail] });
        var recipientLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = recipientEmail, password });
        var recipientToken = (await recipientLogin.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;

        // Donor allowed on /donor, forbidden on /recipient, /collector, /admin
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, "/api/v1/auth/roles/donor", donorToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/recipient", donorToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/collector", donorToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/admin", donorToken));

        // Recipient allowed on /recipient, forbidden on /donor, /collector, /admin
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, "/api/v1/auth/roles/recipient", recipientToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/donor", recipientToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/collector", recipientToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/api/v1/auth/roles/admin", recipientToken));
    }

    private static async Task<HttpStatusCode> GetStatusAsync(HttpClient client, string path, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        return resp.StatusCode;
    }
}
