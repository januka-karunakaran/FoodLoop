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
public sealed class OrganizationsSuspensionEligibilityIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task SuspendAndReinstate_ShouldImmediatelyTogglePublishAndClaimEligibility()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-suspend-{Guid.NewGuid():N}");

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
                        services.AddSingleton<IEmailVerificationSender>(sender);
                    });
                });

            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"susp-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await identityDb.UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }
            var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email = adminEmail,
                password = "StrongPassword#2026!"
            });
            Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);
            var adminToken = (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

            // Donor org setup + approval
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"susp-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateVerifyAndApproveOrgAsync(donorClient, adminClient, $"Eligible Donor {Guid.NewGuid():N}", OrganizationType.Donor);

            // Eligible for publish, not eligible for claim
            var publishOk = await (await donorClient.GetAsync($"/api/v1/organizations/{donorOrg.Id}/eligibility?action=publish")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.True(publishOk!.IsEligible);

            var claimWrongType = await (await donorClient.GetAsync($"/api/v1/organizations/{donorOrg.Id}/eligibility?action=claim")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.False(claimWrongType!.IsEligible);
            Assert.Equal("organizations.wrong_type_for_claim", claimWrongType.FailureCode);

            // Non-admin cannot suspend
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await donorClient.PostAsJsonAsync($"/api/v1/admin/organizations/{donorOrg.Id}/suspend", new SuspendOrganizationRequest("nope"))).StatusCode);

            // Admin suspends -> immediate publish block
            var suspendResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{donorOrg.Id}/suspend",
                new SuspendOrganizationRequest("Repeated late pickups."));
            Assert.Equal(HttpStatusCode.OK, suspendResp.StatusCode);

            var publishBlocked = await (await donorClient.GetAsync($"/api/v1/organizations/{donorOrg.Id}/eligibility?action=publish")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.False(publishBlocked!.IsEligible);
            Assert.Equal("organizations.suspended", publishBlocked.FailureCode);

            // Admin reinstates -> publish eligibility restored immediately
            var reinstateResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{donorOrg.Id}/reinstate",
                new VerificationDecisionRequest("Compliance confirmed."));
            Assert.Equal(HttpStatusCode.OK, reinstateResp.StatusCode);

            var publishRestored = await (await donorClient.GetAsync($"/api/v1/organizations/{donorOrg.Id}/eligibility?action=publish")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.True(publishRestored!.IsEligible);

            // Recipient org setup + approval + immediate suspension block on claim
            using var recipientClient = factory.CreateClient();
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"susp-recip-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recipientOrg = await CreateVerifyAndApproveOrgAsync(recipientClient, adminClient, $"Eligible Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var claimOk = await (await recipientClient.GetAsync($"/api/v1/organizations/{recipientOrg.Id}/eligibility?action=claim")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.True(claimOk!.IsEligible);

            Assert.Equal(
                HttpStatusCode.OK,
                (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{recipientOrg.Id}/suspend", new SuspendOrganizationRequest("Audit hold."))).StatusCode);

            var claimBlocked = await (await recipientClient.GetAsync($"/api/v1/organizations/{recipientOrg.Id}/eligibility?action=claim")).Content.ReadFromJsonAsync<OrganizationEligibilityResult>();
            Assert.False(claimBlocked!.IsEligible);
            Assert.Equal("organizations.suspended", claimBlocked.FailureCode);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
    }

    private static async Task<OrganizationSummaryResponse> CreateVerifyAndApproveOrgAsync(
        HttpClient ownerClient,
        HttpClient adminClient,
        string name,
        OrganizationType type)
    {
        var createResp = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(name, type, "REG-ELIG"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var org = (await createResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/profile",
            new UpdateOrganizationProfileRequest(
                "25 Lake Rd", "Colombo", "Colombo", "00200", "+94 11 400 5000", "org@foodloop.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

        var validPdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(validPdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "doc.pdf");
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("Approved"))).StatusCode);

        return org;
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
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
