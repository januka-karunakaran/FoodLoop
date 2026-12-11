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
public sealed class IdentityPasswordResetIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class CapturingVerificationSender : IEmailVerificationSender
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

    private sealed class CapturingResetSender : IPasswordResetSender
    {
        public ConcurrentDictionary<string, string> Tokens { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task SendResetAsync(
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
    public async Task PasswordReset_ShouldProtectAgainstEnumerationRevokeSessionsAndEnforceSingleUse()
    {
        var verifySender = new CapturingVerificationSender();
        var resetSender = new CapturingResetSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(verifySender);
                    services.RemoveAll<IPasswordResetSender>();
                    services.AddSingleton<IPasswordResetSender>(resetSender);
                });
            });

        using var client = factory.CreateClient();
        var email = $"reset.{Guid.NewGuid():N}@foodloop.lk";
        const string oldPassword = "OldStrongPassword!2026";
        const string newPassword = "NewStrongPassword!2026";

        // Unknown email returns generic 202 Accepted
        var unknownReset = await client.PostAsJsonAsync("/api/v1/auth/password-reset/initiate", new
        {
            email = $"unknown.{Guid.NewGuid():N}@foodloop.lk"
        });
        Assert.Equal(HttpStatusCode.Accepted, unknownReset.StatusCode);

        // Register, verify, and log in
        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Reset Test Donor",
            password = oldPassword,
            role = PlatformRole.Donor
        });
        await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = verifySender.Tokens[email]
        });

        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = oldPassword });
        var loginBody = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var oldAccess = loginBody.GetProperty("accessToken").GetString()!;

        // Initiate reset for known email (returns identical 202 Accepted)
        var knownReset = await client.PostAsJsonAsync("/api/v1/auth/password-reset/initiate", new { email });
        Assert.Equal(HttpStatusCode.Accepted, knownReset.StatusCode);
        Assert.True(resetSender.Tokens.TryGetValue(email, out var resetToken));

        // Complete reset
        var completeResp = await client.PostAsJsonAsync("/api/v1/auth/password-reset/complete", new
        {
            token = resetToken,
            newPassword
        });
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);

        // Replay reset token must fail (single use)
        var replayResp = await client.PostAsJsonAsync("/api/v1/auth/password-reset/complete", new
        {
            token = resetToken,
            newPassword = "AnotherStrongPassword!2026"
        });
        Assert.Equal(HttpStatusCode.BadRequest, replayResp.StatusCode);

        // Old access token must be revoked
        using (var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", oldAccess);
            var meResp = await client.SendAsync(meReq);
            Assert.Equal(HttpStatusCode.Unauthorized, meResp.StatusCode);
        }

        // Old password fails, new password succeeds
        var oldLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = oldPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        var newLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }
}
