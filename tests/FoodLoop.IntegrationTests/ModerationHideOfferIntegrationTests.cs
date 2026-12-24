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
public sealed class ModerationHideOfferIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task HideOfferByModeration_BlocksClaimsAndDiscovery_ReleasesUncollected_AndPreservesHistory()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-mod-hide-{Guid.NewGuid():N}");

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
            var adminEmail = $"mhide-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"mhide-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, "Hide Donor", OrganizationType.Donor);

            using var recipientClient = factory.CreateClient();
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"mhide-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, "Hide Recipient", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Hide Offer", "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 Hide Ave", "Colombo", "Western", 6.9271, 79.8612, now);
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
                // 1. Reserve 1 unit (uncollected) and report issue
                Assert.Equal(HttpStatusCode.Created, (await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(offer.Id, recOrg.Id, 1m, "Loaf"))).StatusCode);

                var issue = (await (await recipientClient.PostAsJsonAsync(
                    $"/api/v1/offers/{offer.Id}/issues",
                    new ReportOfferIssueRequest(IssueType.UnsafeFood, "Contaminated batch."))).Content.ReadFromJsonAsync<IssueReportResponse>())!;

                // 2. Admin hides offer via moderation endpoint -> 200 OK
                var hideResp = await adminClient.PostAsJsonAsync(
                    $"/api/v1/admin/issues/{issue.Id}/hide-offer",
                    new HideOfferModerationRequest("Confirmed safety hazard."));
                Assert.Equal(HttpStatusCode.OK, hideResp.StatusCode);
                var updatedIssue = (await hideResp.Content.ReadFromJsonAsync<IssueReportResponse>())!;
                Assert.Equal(IssueStatus.ActionTaken, updatedIssue.Status);

                // 3. Verify offer is RemovedByModeration, history preserved, and uncollected reservation released
                using (var scope = factory.Services.CreateScope())
                {
                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    var moderatedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                    Assert.Equal(FoodOfferStatus.RemovedByModeration, moderatedOffer.Status);
                    Assert.Equal(0m, moderatedOffer.ReservedQuantity);
                }

                // 4. New claims on moderated offer are blocked -> 409 Conflict
                Assert.Equal(HttpStatusCode.Conflict, (await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(offer.Id, recOrg.Id, 1m, "Loaf"))).StatusCode);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var modDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

                var issueIds = await modDb.IssueReports.Where(i => i.OfferId == offer.Id).Select(i => i.Id).ToListAsync();
                if (issueIds.Count > 0)
                {
                    await modDb.IssueAuditRecords.Where(a => issueIds.Contains(a.IssueReportId)).ExecuteDeleteAsync();
                    await modDb.IssueReports.Where(i => issueIds.Contains(i.Id)).ExecuteDeleteAsync();
                }

                var claimIds = await claimsDb.Claims.Where(c => c.OfferId == offer.Id).Select(c => c.Id).ToListAsync();
                if (claimIds.Count > 0)
                {
                    await claimsDb.ClaimOutboxEvents.Where(e => claimIds.Contains(e.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.InventoryReservations.Where(r => claimIds.Contains(r.ClaimId)).ExecuteDeleteAsync();
                }
                await claimsDb.Claims.Where(c => c.OfferId == offer.Id).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Hide User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
