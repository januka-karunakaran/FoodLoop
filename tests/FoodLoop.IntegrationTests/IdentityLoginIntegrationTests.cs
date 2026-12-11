using System.Collections.Concurrent;
using System.Net;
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
public sealed class IdentityLoginIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task Login_ShouldEnforceVerificationStatusInvalidCredentialsLockoutAndSuspendedPolicy()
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
        var email = $"login.{Guid.NewGuid():N}@foodloop.lk";
        const string password = "StrongPassword!2026";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Login Test Donor",
            password,
            role = PlatformRole.Donor
        });
        Assert.Equal(HttpStatusCode.Accepted, regResponse.StatusCode);

        // 1. Unverified account with valid credentials -> 403 Forbidden
        var unverifiedLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedLogin.StatusCode);

        // 2. Verify email -> active account login succeeds (200 OK)
        var token = sender.Tokens[email];
        var verifyResponse = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var activeLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, activeLogin.StatusCode);
        var activeBody = await activeLogin.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, activeBody.GetProperty("email").GetString());

        // 3. Invalid credentials 5 times -> 401 then 423 Locked
        for (var i = 0; i < 5; i++)
        {
            var badLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email,
                password = "WrongPassword!999"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);
        }

        var lockedLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Locked, lockedLogin.StatusCode);

        // 4. Suspended account -> 403 Forbidden (using a fresh account suspended in DB)
        var suspendedEmail = $"suspended.{Guid.NewGuid():N}@foodloop.lk";
        await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = suspendedEmail,
            fullName = "Suspended Donor",
            password,
            role = PlatformRole.Donor
        });

        await using (var dbContext = fixture.CreateIdentityDbContext())
        {
            var acct = await dbContext.UserAccounts.SingleAsync(
                a => a.NormalizedEmail == UserAccount.NormalizeEmail(suspendedEmail));
            acct.MarkEmailVerified(DateTimeOffset.UtcNow);
            acct.Suspend(DateTimeOffset.UtcNow);
            await dbContext.SaveChangesAsync();
        }

        var suspendedLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = suspendedEmail,
            password
        });
        Assert.Equal(HttpStatusCode.Forbidden, suspendedLogin.StatusCode);
    }
}
