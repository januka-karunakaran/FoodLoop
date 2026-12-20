using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersAuditIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OfferAuditRecords_ShouldRecordAppendOnlyTrail_AndRollbackAtomicallyOnFailure()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-offaudit-{Guid.NewGuid():N}");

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
            }

            // Admin setup
            using var adminClient = factory.CreateClient();
            var adminEmail = $"oa-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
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

            // Verified Donor setup
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"oa-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

            var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Audit Donor {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "OA-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/profile",
                new UpdateOrganizationProfileRequest("10 Rd", "Colombo", "Colombo", "00100", "+94 11 111 2222", "oa@donor.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

            var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(pdfBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", "cert.pdf");
            Assert.Equal(HttpStatusCode.Created, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("OK"))).StatusCode);

            // Execute full offer lifecycle
            var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id, "Audit Bread", "Fresh loaves", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

            var now = DateTimeOffset.UtcNow;
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/pickup",
                new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Rd", "Colombo", "Colombo", 6.9271, 79.8612))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/safety",
                new UpdateOfferSafetyDetailsRequest(StorageCondition.Ambient, "Contains gluten", null, now.AddMinutes(-15), now.AddHours(6), true))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/offers/{offer.Id}/publish", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PatchAsJsonAsync($"/api/v1/offers/{offer.Id}/quantity", new AdjustOfferQuantityRequest(15m))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsJsonAsync($"/api/v1/offers/{offer.Id}/cancel", new CancelOfferRequest("Done"))).StatusCode);

            var auditResp = await donorClient.GetAsync($"/api/v1/offers/{offer.Id}/audit-records");
            Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
            var records = (await auditResp.Content.ReadFromJsonAsync<List<OfferAuditRecordResponse>>())!;

            Assert.Equal(6, records.Count);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.DraftCreated && r.NewStatus == FoodOfferStatus.Draft);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.PickupUpdated);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.SafetyUpdated);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.Published && r.PreviousStatus == FoodOfferStatus.Draft && r.NewStatus == FoodOfferStatus.Published);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.QuantityAdjusted && r.PreviousTotalQuantity == 10m && r.NewTotalQuantity == 15m);
            Assert.Contains(records, r => r.EventType == OfferAuditEventType.Cancelled && r.NewStatus == FoodOfferStatus.Cancelled);

            // Cross-tenant cannot read audit records
            using var outsiderClient = factory.CreateClient();
            var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"oa-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/offers/{offer.Id}/audit-records")).StatusCode);

            // Transaction rollback leaves zero audit rows for rolled-back mutation
            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                await using var tx = await offersDb.Database.BeginTransactionAsync();

                var rolledBackAudit = OfferAuditRecord.Create(
                    offer.Id,
                    org.Id,
                    null,
                    OfferAuditEventType.Expired,
                    FoodOfferStatus.Cancelled,
                    FoodOfferStatus.Expired,
                    15m,
                    15m,
                    0m,
                    0m,
                    "Should roll back",
                    DateTimeOffset.UtcNow);
                offersDb.OfferAuditRecords.Add(rolledBackAudit);
                await offersDb.SaveChangesAsync();
                await tx.RollbackAsync();

                offersDb.ChangeTracker.Clear();
                var exists = await offersDb.OfferAuditRecords.AnyAsync(r => r.Id == rolledBackAudit.Id);
                Assert.False(exists);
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
