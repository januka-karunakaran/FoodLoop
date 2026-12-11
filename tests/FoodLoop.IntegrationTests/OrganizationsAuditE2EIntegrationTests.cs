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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsAuditE2EIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task FullOrganizationLifecycle_ShouldPersistPrivacySafeAuditEvents_AndPreventPrivateEvidenceLeakage()
    {
        var emailSender = new CapturingVerificationSender();
        var inviteSender = new CapturingInvitationSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-e2e-{Guid.NewGuid():N}");

        try
        {
            await using var factory = new FoodLoopApiFactory(fixture)
                .WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.ConfigureAppConfiguration((_, config) =>
                    {
                        config.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["OrganizationsStorage:RootPath"] = tempStorageRoot
                        });
                    });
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

            // Admin setup
            using var adminClient = factory.CreateClient();
            var adminEmail = $"e2e-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, emailSender, adminEmail, PlatformRole.Donor);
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

            // 1. Owner creates org, updates profile, uploads evidence, submits
            using var ownerClient = factory.CreateClient();
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, emailSender, $"e2e-owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

            var org = (await (await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"E2E Donor {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "E2E-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/profile",
                new UpdateOrganizationProfileRequest(
                    "88 Galle Rd", "Colombo", "Colombo", "00300", "+94 11 700 8000", "e2e@donor.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

            var validPdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(validPdfBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", "permit.pdf");
            var evidenceResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form);
            Assert.Equal(HttpStatusCode.Created, evidenceResp.StatusCode);
            var evidence = (await evidenceResp.Content.ReadFromJsonAsync<VerificationEvidenceResponse>())!;

            Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);

            // 2. Admin requests more info -> Owner resubmits -> Admin approves -> Admin suspends -> Admin reinstates
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org.Id}/request-more-info",
                new VerificationDecisionRequest("Clarify address."))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org.Id}/approve",
                new VerificationDecisionRequest("Approved."))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org.Id}/suspend",
                new SuspendOrganizationRequest("Routine check."))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org.Id}/reinstate",
                new VerificationDecisionRequest("Cleared."))).StatusCode);

            // 3. Invite staff -> accept -> revoke
            var staffEmail = $"e2e-staff-{Guid.NewGuid():N}@foodloop.lk";
            Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/invitations",
                new CreateOrganizationInvitationRequest(staffEmail, OrganizationRole.Staff))).StatusCode);
            var rawInviteToken = inviteSender.Tokens[staffEmail];

            using var staffClient = factory.CreateClient();
            var staffJwt = await RegisterVerifyAndLoginAsync(staffClient, emailSender, staffEmail, PlatformRole.Donor);
            staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffJwt);

            Assert.Equal(HttpStatusCode.OK, (await staffClient.PostAsJsonAsync(
                "/api/v1/organizations/invitations/accept",
                new AcceptOrganizationInvitationRequest(rawInviteToken))).StatusCode);

            var members = (await (await ownerClient.GetAsync($"/api/v1/organizations/{org.Id}/members")).Content.ReadFromJsonAsync<List<OrganizationMemberResponse>>())!;
            var staffMembership = members.Single(m => m.Role == OrganizationRole.Staff);
            Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/members/{staffMembership.Id}/revoke", null)).StatusCode);

            // 4. Revoked staff & outsiders cannot read audit events or private evidence
            Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync($"/api/v1/organizations/{org.Id}/audit-events")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence/{evidence.Id}/download")).StatusCode);

            // 5. Owner inspects full audit trail and verifies zero secret/path leakage
            var auditResp = await ownerClient.GetAsync($"/api/v1/organizations/{org.Id}/audit-events");
            Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
            var events = (await auditResp.Content.ReadFromJsonAsync<List<OrganizationAuditEventResponse>>())!;

            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.OrganizationCreated);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.ProfileUpdated);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.EvidenceUploaded);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.VerificationSubmitted);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.VerificationMoreInfoRequested);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.VerificationApproved);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.OrganizationSuspended);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.OrganizationReinstated);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.InvitationIssued);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.InvitationAccepted);
            Assert.Contains(events, e => e.EventType == OrganizationAuditEventType.MembershipRevoked);

            foreach (var ev in events)
            {
                Assert.DoesNotContain(".bin", ev.Summary, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(tempStorageRoot, ev.Summary, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(rawInviteToken, ev.Summary, StringComparison.Ordinal);
            }
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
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
