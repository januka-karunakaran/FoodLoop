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
public sealed class ModerationOfferIssueIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OfferIssueEndpoint_EnforcesVisibility_DuplicateGuard_AndRateLimits()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-mod-off-{Guid.NewGuid():N}");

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
            var adminEmail = $"moff-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"moff-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, "Mod Offer Donor", OrganizationType.Donor);

            using var reporterClient = factory.CreateClient();
            var repToken = await RegisterVerifyAndLoginAsync(reporterClient, sender, $"moff-rep-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            reporterClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", repToken);

            var now = DateTimeOffset.UtcNow;
            var draftOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Draft Offer", "Hidden", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            var publishedOffers = Enumerable.Range(0, 6).Select(i =>
            {
                var o = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), $"Pub Offer {i}", "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
                o.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 Mod Ave", "Colombo", "Western", 6.9271, 79.8612, now);
                o.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);
                o.Publish(now);
                return o;
            }).ToList();

            var allOfferIds = publishedOffers.Select(o => o.Id).Append(draftOffer.Id).ToList();

            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                offersDb.FoodOffers.Add(draftOffer);
                offersDb.FoodOffers.AddRange(publishedOffers);
                await offersDb.SaveChangesAsync();
            }

            try
            {
                // 1. Draft offer cannot be reported -> 403 Forbidden
                Assert.Equal(HttpStatusCode.Forbidden, (await reporterClient.PostAsJsonAsync(
                    $"/api/v1/offers/{draftOffer.Id}/issues",
                    new ReportOfferIssueRequest(IssueType.UnsafeFood, "Draft report"))).StatusCode);

                // 2. Published offer report -> 201 Created; duplicate -> 409 Conflict
                Assert.Equal(HttpStatusCode.Created, (await reporterClient.PostAsJsonAsync(
                    $"/api/v1/offers/{publishedOffers[0].Id}/issues",
                    new ReportOfferIssueRequest(IssueType.InaccurateListing, "Wrong info"))).StatusCode);

                Assert.Equal(HttpStatusCode.Conflict, (await reporterClient.PostAsJsonAsync(
                    $"/api/v1/offers/{publishedOffers[0].Id}/issues",
                    new ReportOfferIssueRequest(IssueType.SuspiciousActivity, "Dup"))).StatusCode);

                // 3. Reports 2..5 succeed; 6th hits 429 TooManyRequests
                for (var i = 1; i < 5; i++)
                {
                    Assert.Equal(HttpStatusCode.Created, (await reporterClient.PostAsJsonAsync(
                        $"/api/v1/offers/{publishedOffers[i].Id}/issues",
                        new ReportOfferIssueRequest(IssueType.UnsafeFood, $"Issue {i}"))).StatusCode);
                }

                Assert.Equal(HttpStatusCode.TooManyRequests, (await reporterClient.PostAsJsonAsync(
                    $"/api/v1/offers/{publishedOffers[5].Id}/issues",
                    new ReportOfferIssueRequest(IssueType.SuspiciousActivity, "Over rate limit"))).StatusCode);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var modDb = scope.ServiceProvider.GetRequiredService<ModerationDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();

                var issueIds = await modDb.IssueReports.Where(i => i.OfferId.HasValue && allOfferIds.Contains(i.OfferId.Value)).Select(i => i.Id).ToListAsync();
                if (issueIds.Count > 0)
                {
                    await modDb.IssueAuditRecords.Where(a => issueIds.Contains(a.IssueReportId)).ExecuteDeleteAsync();
                    await modDb.IssueReports.Where(i => issueIds.Contains(i.Id)).ExecuteDeleteAsync();
                }

                await offersDb.FoodOffers.Where(o => allOfferIds.Contains(o.Id)).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Mod Off User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
