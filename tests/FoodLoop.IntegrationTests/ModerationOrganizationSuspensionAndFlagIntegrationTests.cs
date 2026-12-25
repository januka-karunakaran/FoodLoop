using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.Modules.Offers.Application;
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
public sealed class ModerationOrganizationSuspensionAndFlagIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task ModerationFlagAndSuspension_EnforcePolicyAcrossOfferPublishAndClaims()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-mod-susp-{Guid.NewGuid():N}");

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
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<PickupDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ModerationDbContext>().Database.MigrateAsync();
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"msusp-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"msusp-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, "Susp Donor", OrganizationType.Donor);

            using var recipientClient = factory.CreateClient();
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"msusp-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, "Susp Recipient", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var publishedOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Susp Pub Offer", "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            publishedOffer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 Susp Ave", "Colombo", "Western", 6.9271, 79.8612, now);
            publishedOffer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);
            publishedOffer.Publish(now);

            var draftOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Susp Draft Offer", "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            draftOffer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 Susp Ave", "Colombo", "Western", 6.9271, 79.8612, now);
            draftOffer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);

            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                offersDb.FoodOffers.AddRange(publishedOffer, draftOffer);
                await offersDb.SaveChangesAsync();
            }

            try
            {
                // 1. Flag and clear flag on donor organization -> 200 OK
                var flagResp = await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/organizations/{donorOrg.Id}/flag",
                    new SuspendOrganizationRequest("Under investigation"));
                Assert.Equal(HttpStatusCode.OK, flagResp.StatusCode);
                var flagged = (await flagResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
                Assert.True(flagged.IsFlagged);
                Assert.Equal("Under investigation", flagged.FlagReason);

                var clearResp = await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/organizations/{donorOrg.Id}/clear-flag",
                    new VerificationDecisionRequest("Cleared"));
                Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);
                var cleared = (await clearResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
                Assert.False(cleared.IsFlagged);

                // 2. Report offer issue and suspend donor organization via moderation endpoint
                var issue = (await (await recipientClient.PostAsJsonAsync(
                    $"/api/v1/offers/{publishedOffer.Id}/issues",
                    new ReportOfferIssueRequest(IssueType.UnsafeFood, "Unsafe handling."))).Content.ReadFromJsonAsync<IssueReportResponse>())!;

                var suspResp = await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/suspend-organization",
                    new SuspendOrganizationModerationRequest("Confirmed repeated safety violations."));
                Assert.Equal(HttpStatusCode.OK, suspResp.StatusCode);
                var updatedIssue = (await suspResp.Content.ReadFromJsonAsync<IssueReportResponse>())!;
                Assert.Equal(IssueStatus.ActionTaken, updatedIssue.Status);

                // 3. Suspended donor cannot publish new offers -> 403 Forbidden
                var publishWhileSuspended = await donorClient.PostAsync($"/api/v1/offers/{draftOffer.Id}/publish", null);
                Assert.Equal(HttpStatusCode.Forbidden, publishWhileSuspended.StatusCode);

                // 4. Suspended recipient cannot claim offers -> 403 Forbidden
                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/organizations/{recOrg.Id}/suspend",
                    new SuspendOrganizationRequest("Abusive claims"))).StatusCode);

                var claimWhileSuspended = await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(publishedOffer.Id, recOrg.Id, 1m, "Loaf"));
                Assert.Equal(HttpStatusCode.Forbidden, claimWhileSuspended.StatusCode);

                // 5. Reinstating donor restores publish eligibility -> 200 OK
                Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/organizations/{donorOrg.Id}/reinstate",
                    new VerificationDecisionRequest("Remediation verified"))).StatusCode);

                var publishAfterReinstate = await donorClient.PostAsync($"/api/v1/offers/{draftOffer.Id}/publish", null);
                Assert.Equal(HttpStatusCode.OK, publishAfterReinstate.StatusCode);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var modDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

                var issueIds = await modDb.IssueReports.Where(i => i.OfferId == publishedOffer.Id).Select(i => i.Id).ToListAsync();
                if (issueIds.Count > 0)
                {
                    await modDb.IssueAuditRecords.Where(a => issueIds.Contains(a.IssueReportId)).ExecuteDeleteAsync();
                    await modDb.IssueReports.Where(i => issueIds.Contains(i.Id)).ExecuteDeleteAsync();
                }

                await offersDb.OfferAuditRecords.Where(a => a.OfferId == publishedOffer.Id || a.OfferId == draftOffer.Id).ExecuteDeleteAsync();
                await offersDb.FoodOffers.Where(o => o.Id == publishedOffer.Id || o.Id == draftOffer.Id).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Susp User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
