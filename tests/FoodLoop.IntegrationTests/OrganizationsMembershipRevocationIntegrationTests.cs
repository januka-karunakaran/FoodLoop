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
public sealed class OrganizationsMembershipRevocationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task MembershipRevocation_ShouldImmediatelyRemovePermissions_AndIsolateCrossOrganizationAccess()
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

        // Org A + Owner A
        using var ownerAClient = factory.CreateClient();
        var ownerAToken = await RegisterVerifyAndLoginAsync(ownerAClient, emailSender, $"rev-ownera-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        ownerAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerAToken);
        var orgA = (await (await ownerAClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Org A {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "ORGA-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        // Org B + Owner B
        using var ownerBClient = factory.CreateClient();
        var ownerBToken = await RegisterVerifyAndLoginAsync(ownerBClient, emailSender, $"rev-ownerb-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
        ownerBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerBToken);
        var orgB = (await (await ownerBClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Org B {Guid.NewGuid():N}",
            OrganizationType.Recipient,
            "ORGB-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        // Invite Staff into Org A
        var staffEmail = $"rev-staff-{Guid.NewGuid():N}@foodloop.lk";
        Assert.Equal(HttpStatusCode.Created, (await ownerAClient.PostAsJsonAsync(
            $"/api/v1/organizations/{orgA.Id}/invitations",
            new CreateOrganizationInvitationRequest(staffEmail, OrganizationRole.Staff))).StatusCode);

        using var staffClient = factory.CreateClient();
        var staffToken = await RegisterVerifyAndLoginAsync(staffClient, emailSender, staffEmail, PlatformRole.Donor);
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        Assert.Equal(HttpStatusCode.OK, (await staffClient.PostAsJsonAsync(
            "/api/v1/organizations/invitations/accept",
            new AcceptOrganizationInvitationRequest(inviteSender.Tokens[staffEmail]))).StatusCode);

        // 1. Staff has scoped permissions in Org A, zero permissions in Org B
        var orgAPerms = await (await staffClient.GetAsync($"/api/v1/organizations/{orgA.Id}/permissions/me")).Content.ReadFromJsonAsync<OrganizationScopedPermissions>();
        Assert.True(orgAPerms!.IsActiveMember);
        Assert.Equal(OrganizationRole.Staff, orgAPerms.Role);
        Assert.Contains(OrganizationPermission.EditProfile, orgAPerms.Permissions);

        var orgBPerms = await (await staffClient.GetAsync($"/api/v1/organizations/{orgB.Id}/permissions/me")).Content.ReadFromJsonAsync<OrganizationScopedPermissions>();
        Assert.False(orgBPerms!.IsActiveMember);
        Assert.Empty(orgBPerms.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync($"/api/v1/organizations/{orgB.Id}/members")).StatusCode);

        // 2. Owner A lists members and finds Staff membershipId
        var membersResp = await ownerAClient.GetAsync($"/api/v1/organizations/{orgA.Id}/members");
        Assert.Equal(HttpStatusCode.OK, membersResp.StatusCode);
        var members = (await membersResp.Content.ReadFromJsonAsync<List<OrganizationMemberResponse>>())!;
        var staffMembership = members.Single(m => m.Role == OrganizationRole.Staff);

        // 3. Cross-organization isolation: Owner B cannot revoke Org A's membership
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await ownerBClient.PostAsync($"/api/v1/organizations/{orgA.Id}/members/{staffMembership.Id}/revoke", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await ownerBClient.PostAsync($"/api/v1/organizations/{orgB.Id}/members/{staffMembership.Id}/revoke", null)).StatusCode);

        // 4. Owner A revokes Staff -> immediate loss of access and scoped permissions
        var revokeResp = await ownerAClient.PostAsync($"/api/v1/organizations/{orgA.Id}/members/{staffMembership.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);
        var revoked = (await revokeResp.Content.ReadFromJsonAsync<OrganizationMemberResponse>())!;
        Assert.Equal(MembershipStatus.Revoked, revoked.Status);

        var permsAfterRevoke = await (await staffClient.GetAsync($"/api/v1/organizations/{orgA.Id}/permissions/me")).Content.ReadFromJsonAsync<OrganizationScopedPermissions>();
        Assert.False(permsAfterRevoke!.IsActiveMember);
        Assert.Equal(MembershipStatus.Revoked, permsAfterRevoke.Status);
        Assert.Empty(permsAfterRevoke.Permissions);

        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync($"/api/v1/organizations/{orgA.Id}")).StatusCode);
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
