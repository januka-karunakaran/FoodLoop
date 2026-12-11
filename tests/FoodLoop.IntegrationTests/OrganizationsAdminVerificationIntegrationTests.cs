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
public sealed class OrganizationsAdminVerificationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task AdminVerificationWorkflow_ShouldEnforceAdminOnlyAccess_AndProcessQueueDecisions()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-admin-{Guid.NewGuid():N}");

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

            // 1. Owner creates, completes profile, uploads evidence, and submits 2 organizations
            using var ownerClient = factory.CreateClient();
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"adm-owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

            var org1 = await CreateAndSubmitOrgAsync(ownerClient, $"Verified Bakery {Guid.NewGuid():N}", OrganizationType.Donor);
            var org2 = await CreateAndSubmitOrgAsync(ownerClient, $"Rejected Shelter {Guid.NewGuid():N}", OrganizationType.Recipient);

            // 2. Non-admin cannot access admin verification queue or decision endpoints
            Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync("/api/v1/admin/organizations/verification-queue")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org1.Id}/approve", new VerificationDecisionRequest("ok"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org1.Id}/request-more-info", new VerificationDecisionRequest("need doc"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org1.Id}/reject", new VerificationDecisionRequest("invalid"))).StatusCode);

            // 3. Unauthenticated caller gets 401 Unauthorized
            using var anonClient = factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/v1/admin/organizations/verification-queue")).StatusCode);

            // 4. Administrator inspects queue, requests more info, owner resubmits, admin approves org1 and rejects org2
            using var adminClient = factory.CreateClient();
            var adminEmail = $"adm-user-{Guid.NewGuid():N}@foodloop.lk";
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

            var queueResp = await adminClient.GetAsync("/api/v1/admin/organizations/verification-queue");
            Assert.Equal(HttpStatusCode.OK, queueResp.StatusCode);
            var queue = (await queueResp.Content.ReadFromJsonAsync<List<AdminVerificationQueueItem>>())!;
            Assert.Contains(queue, q => q.Id == org1.Id && q.EvidenceCount == 1);
            Assert.Contains(queue, q => q.Id == org2.Id && q.EvidenceCount == 1);

            // Request more info on org1
            var moreInfoResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org1.Id}/request-more-info",
                new VerificationDecisionRequest("Upload higher-resolution registration."));
            Assert.Equal(HttpStatusCode.OK, moreInfoResp.StatusCode);
            Assert.Equal(
                OrganizationVerificationStatus.NeedsMoreInfo,
                (await moreInfoResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!.VerificationStatus);

            // Owner resubmits org1
            var resubmitResp = await ownerClient.PostAsync($"/api/v1/organizations/{org1.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.OK, resubmitResp.StatusCode);

            // Admin approves org1
            var approveResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org1.Id}/approve",
                new VerificationDecisionRequest("Verified."));
            Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
            var approved = (await approveResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
            Assert.Equal(OrganizationVerificationStatus.Verified, approved.VerificationStatus);
            Assert.Equal("Verified.", approved.VerificationNotes);

            // Approving an already Verified org -> 409 Conflict
            var doubleApproveResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org1.Id}/approve",
                new VerificationDecisionRequest("Again."));
            Assert.Equal(HttpStatusCode.Conflict, doubleApproveResp.StatusCode);

            // Admin rejects org2
            var rejectResp = await adminClient.PostAsJsonAsync(
                $"/api/v1/admin/organizations/{org2.Id}/reject",
                new VerificationDecisionRequest("Unrecognized registration number."));
            Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);
            var rejected = (await rejectResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
            Assert.Equal(OrganizationVerificationStatus.Rejected, rejected.VerificationStatus);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
    }

    private static async Task<OrganizationSummaryResponse> CreateAndSubmitOrgAsync(
        HttpClient ownerClient,
        string name,
        OrganizationType type)
    {
        var createResp = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(name, type, "REG-99"));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var org = (await createResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var profileResp = await ownerClient.PutAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/profile",
            new UpdateOrganizationProfileRequest(
                "25 Lake Rd", "Colombo", "Colombo", "00200", "+94 11 400 5000", "org@foodloop.lk", "Colombo", 6.9271, 79.8612));
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);

        var validPdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(validPdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "doc.pdf");
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);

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
