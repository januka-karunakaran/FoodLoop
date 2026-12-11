using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentityVerificationIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class CapturingEmailVerificationSender : IEmailVerificationSender
    {
        public ConcurrentDictionary<string, string> TokensByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task SendVerificationAsync(
            Guid userAccountId,
            string email,
            string rawToken,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken)
        {
            TokensByEmail[email] = rawToken;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RegisterAndVerifyEmail_ShouldActivateAccountAndRejectTokenReplay()
    {
        var sender = new CapturingEmailVerificationSender();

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

        var email = $"verify.{Guid.NewGuid():N}@foodloop.lk";

        var registerResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Verify Test Org",
            password = "StrongPassword!2026",
            role = PlatformRole.RecipientOrganization
        });
        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);

        Assert.True(sender.TokensByEmail.TryGetValue(email, out var rawToken));
        Assert.False(string.IsNullOrWhiteSpace(rawToken));

        var verifyResponse = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = rawToken
        });
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        // Replay must fail
        var replayResponse = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = rawToken
        });
        Assert.Equal(HttpStatusCode.BadRequest, replayResponse.StatusCode);

        await using var dbContext = fixture.CreateIdentityDbContext();
        var account = await dbContext.UserAccounts
            .AsNoTracking()
            .SingleAsync(a => a.NormalizedEmail == UserAccount.NormalizeEmail(email));

        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.NotNull(account.EmailVerifiedAtUtc);
    }
}
