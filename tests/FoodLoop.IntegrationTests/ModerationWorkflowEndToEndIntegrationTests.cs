using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ModerationWorkflowEndToEndIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task ReportToResolutionTrace_ExecutesFullModerationWorkflowWithImmutableAudit()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-mod-e2e-{Guid.NewGuid():N}");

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
                            ["OrganizationsStorage:RootPath"] = tempStorageRoot,
                            ["PrivateObjectStorage:LocalRootPath"] = tempStorageRoot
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
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<PickupDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ModerationDbContext>().Database.MigrateAsync();
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"me2e-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }
            var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
            var adminToken = (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"me2e-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, "E2E Mod Donor", OrganizationType.Donor);

            using var reporterClient = factory.CreateClient();
            var repToken = await RegisterVerifyAndLoginAsync(reporterClient, sender, $"me2e-rep-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            reporterClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", repToken);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "E2E Mod Offer", "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 E2E Ave", "Colombo", "Western", 6.9271, 79.8612, now);
            offer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);
            offer.Publish(now);

            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                offersDb.FoodOffers.Add(offer);
                await offersDb.SaveChangesAsync();
            }

            try
            {
                // 1. Report UnsafeFood issue
                var issue = (await (await reporterClient.PostAsJsonAsync(
                    $"/api/v1/offers/{offer.Id}/issues",
                    new ReportOfferIssueRequest(IssueType.UnsafeFood, "Visible spoilage on delivery."))).Content.ReadFromJsonAsync<IssueReportResponse>())!;

                // 2. Attach private evidence
                var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
                using var form = new MultipartFormDataContent();
                var fileContent = new ByteArrayContent(pdfBytes);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                form.Add(fileContent, "file", "inspection.pdf");
                Assert.Equal(HttpStatusCode.Created, (await reporterClient.PostAsync($"/api/v1/issues/{issue.Id}/evidence", form)).StatusCode);

                // 3. Admin triages -> UnderReview -> Hide Offer -> Suspend Donor -> Resolve
                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/transition",
                    new TransitionIssueStatusRequest(IssueStatus.UnderReview))).StatusCode);

                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/hide-offer",
                    new HideOfferModerationRequest("Offer removed due to spoilage evidence."))).StatusCode);

                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/suspend-organization",
                    new SuspendOrganizationModerationRequest("Donor suspended pending hygiene audit."))).StatusCode);

                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/transition",
                    new TransitionIssueStatusRequest(IssueStatus.Resolved, "Containment and donor notification completed."))).StatusCode);

                // 4. Verify complete report-to-resolution trace in Admin Detail
                var detail = (await (await adminClient.GetAsync($"/api/v1/admin/issues/{issue.Id}"))
                    .Content.ReadFromJsonAsync<AdminIssueDetailResponse>())!;
                Assert.Equal(IssueStatus.Resolved, detail.Report.Status);
                Assert.Single(detail.Evidences);
                Assert.Collection(
                    detail.Audits.Select(a => a.Action),
                    a => Assert.Equal("OfferIssueReported", a),
                    a => Assert.Equal("IssueEvidenceAttached", a),
                    a => Assert.Equal("IssueTransitionedToUnderReview", a),
                    a => Assert.Equal("OfferHiddenByModeration", a),
                    a => Assert.Equal("OrganizationSuspendedByModeration", a),
                    a => Assert.Equal("IssueTransitionedToResolved", a));
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var modDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

                var issueIds = await modDb.IssueReports.Where(i => i.OfferId == offer.Id).Select(i => i.Id).ToListAsync();
                if (issueIds.Count > 0)
                {
                    await modDb.IssueEvidences.Where(e => issueIds.Contains(e.IssueReportId)).ExecuteDeleteAsync();
                    await modDb.IssueAuditRecords.Where(a => issueIds.Contains(a.IssueReportId)).ExecuteDeleteAsync();
                    await modDb.IssueReports.Where(i => issueIds.Contains(i.Id)).ExecuteDeleteAsync();
                }

                await offersDb.OfferAuditRecords.Where(a => a.OfferId == offer.Id).ExecuteDeleteAsync();
                await offersDb.FoodOffers.Where(o => o.Id == offer.Id).ExecuteDeleteAsync();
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

    private static async Task<OrganizationSummaryResponse> CreateAndVerifyOrgAsync(
        HttpClient memberClient,
        HttpClient adminClient,
        string name,
        OrganizationType type)
    {
        var org = (await (await memberClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            name,
            type,
            $"REG-{Guid.NewGuid():N}"[..12]))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        Assert.Equal(HttpStatusCode.OK, (await memberClient.PutAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/profile",
            new UpdateOrganizationProfileRequest("10 Private St", "Colombo", "Colombo", "00100", "+94 11 111 2222", "org@foodloop.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

        var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(pdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "cert.pdf");
        Assert.Equal(HttpStatusCode.Created, (await memberClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await memberClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("OK"))).StatusCode);

        return org;
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Mod E2E User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
