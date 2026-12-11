using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsInvitationIntegrationTests(PostgresContainerFixture fixture)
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

    private sealed class CapturingInvitationSender : IOrganizationInvitationSender
    {
        public ConcurrentDictionary<string, string> Tokens { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task SendInvitationAsync(
            Guid organizationId,
            string organizationName,
            string invitedEmail,
            OrganizationRole role,
            string rawToken,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken)
        {
            Tokens[invitedEmail] = rawToken;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task InvitationLifecycle_ShouldEnforceWrongIdentityReplayAndExpiry()
    {
        var emailSender = new CapturingVerificationSender();
        var inviteSender = new CapturingInvitationSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(emailSender);
                    services.RemoveAll<IOrganizationInvitationSender>();
                    services.AddSingleton<IOrganizationInvitationSender>(inviteSender);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
        }

        using var ownerClient = factory.CreateClient();
        var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, emailSender, $"inv-owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var createResp = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Invite Org {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "INV-001"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var org = (await createResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var staffEmail = $"inv-staff-{Guid.NewGuid():N}@foodloop.lk";
        var inviteResp = await ownerClient.PostAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/invitations",
            new CreateOrganizationInvitationRequest(staffEmail, OrganizationRole.Staff));
        Assert.Equal(HttpStatusCode.Created, inviteResp.StatusCode);
        var rawToken = inviteSender.Tokens[staffEmail];

        // 1. Wrong identity cannot accept -> 403 Forbidden
        using var wrongClient = factory.CreateClient();
        var wrongToken = await RegisterVerifyAndLoginAsync(wrongClient, emailSender, $"inv-wrong-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        wrongClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", wrongToken);

        var wrongAcceptResp = await wrongClient.PostAsJsonAsync(
            "/api/v1/organizations/invitations/accept",
            new AcceptOrganizationInvitationRequest(rawToken));
        Assert.Equal(HttpStatusCode.Forbidden, wrongAcceptResp.StatusCode);

        // 2. Intended recipient accepts -> 200 OK with Staff role
        using var staffClient = factory.CreateClient();
        var staffJwt = await RegisterVerifyAndLoginAsync(staffClient, emailSender, staffEmail, PlatformRole.Donor);
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffJwt);

        var acceptResp = await staffClient.PostAsJsonAsync(
            "/api/v1/organizations/invitations/accept",
            new AcceptOrganizationInvitationRequest(rawToken));
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var accepted = (await acceptResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;
        Assert.Equal(OrganizationRole.Staff, accepted.MyRole);

        // 3. Replay of same token -> 409 Conflict
        var replayResp = await staffClient.PostAsJsonAsync(
            "/api/v1/organizations/invitations/accept",
            new AcceptOrganizationInvitationRequest(rawToken));
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);

        // 4. Expired invitation -> 400 BadRequest
        var expiredEmail = $"inv-expired-{Guid.NewGuid():N}@foodloop.lk";
        using var expiredClient = factory.CreateClient();
        var expiredJwt = await RegisterVerifyAndLoginAsync(expiredClient, emailSender, expiredEmail, PlatformRole.Collector);
        expiredClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);

        var expiredInviteResp = await ownerClient.PostAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/invitations",
            new CreateOrganizationInvitationRequest(expiredEmail, OrganizationRole.Collector));
        Assert.Equal(HttpStatusCode.Created, expiredInviteResp.StatusCode);
        var expiredSummary = (await expiredInviteResp.Content.ReadFromJsonAsync<InvitationSummaryResponse>())!;
        var expiredRawToken = inviteSender.Tokens[expiredEmail];

        using (var scope = factory.Services.CreateScope())
        {
            var orgDb = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();
            await orgDb.Invitations
                .Where(i => i.Id == expiredSummary.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAtUtc, DateTimeOffset.UtcNow.AddMinutes(-5)));
        }

        var expiredAcceptResp = await expiredClient.PostAsJsonAsync(
            "/api/v1/organizations/invitations/accept",
            new AcceptOrganizationInvitationRequest(expiredRawToken));
        Assert.Equal(HttpStatusCode.BadRequest, expiredAcceptResp.StatusCode);
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingVerificationSender sender,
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
