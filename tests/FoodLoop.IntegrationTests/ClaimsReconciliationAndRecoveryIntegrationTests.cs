using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Api.Services;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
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
public sealed class ClaimsReconciliationAndRecoveryIntegrationTests(PostgresContainerFixture fixture)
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

    private sealed class MutableTimeProvider(DateTimeOffset initialNow) : TimeProvider
    {
        public DateTimeOffset CurrentNow { get; set; } = initialNow;
        public override DateTimeOffset GetUtcNow() => CurrentNow;
    }

    [Fact]
    public async Task WorkerRestartRecovery_ExcludesExpiredOfferFromDiscovery_AndDetectsInventoryDrift()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-reconcile-{Guid.NewGuid():N}");
        var baseNow = DateTimeOffset.UtcNow;
        var clock = new MutableTimeProvider(baseNow);

        var offer = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Restart Recovery Loaves", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, baseNow);
        offer.SetPickupWindowAndLocation(baseNow.AddMinutes(5), baseNow.AddHours(1), baseNow.AddHours(1), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, baseNow);
        offer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, baseNow.AddHours(3), true, baseNow);
        offer.Publish(baseNow);

        try
        {
            string adminEmail = $"rec-admin-{Guid.NewGuid():N}@foodloop.lk";
            Guid recOrgId;
            string recToken;
            Guid claimId;

            // Phase 1: Boot first worker/host, create claim, then shut down host (simulating worker restart)
            await using (var factory1 = CreateFactory(sender, clock, tempStorageRoot))
            {
                using (var scope = factory1.Services.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                    await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
                    await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                    await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
                    await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();

                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    offersDb.FoodOffers.Add(offer);
                    await offersDb.SaveChangesAsync();
                }

                using var adminClient1 = factory1.CreateClient();
                await RegisterVerifyAndLoginAsync(adminClient1, sender, adminEmail, PlatformRole.Donor);
                using (var scope = factory1.Services.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts
                        .Where(u => u.Email == adminEmail)
                        .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
                }
                var adminLogin1 = await adminClient1.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
                adminClient1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                    "Bearer",
                    (await adminLogin1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!);

                using var recClient1 = factory1.CreateClient();
                recToken = await RegisterVerifyAndLoginAsync(recClient1, sender, $"rec-user-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
                recClient1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
                var recOrg = await CreateAndVerifyOrgAsync(recClient1, adminClient1, $"Recovery Rec {Guid.NewGuid():N}");
                recOrgId = recOrg.Id;

                var claimResp = await recClient1.PostAsJsonAsync("/api/v1/claims", new CreateClaimRequest(offer.Id, recOrgId, 4m, "Loaf"));
                Assert.Equal(HttpStatusCode.Created, claimResp.StatusCode);
                claimId = (await claimResp.Content.ReadFromJsonAsync<ClaimResponse>())!.Id;
            }

            // Phase 2: Advance clock past expiry and boot a fresh worker/host (worker restart recovery)
            clock.CurrentNow = baseNow.AddMinutes(65);
            await using var factory2 = CreateFactory(sender, clock, tempStorageRoot);

            using (var scope = factory2.Services.CreateScope())
            {
                var offerExpiry = scope.ServiceProvider.GetRequiredService<IOfferExpiryService>();
                var expiredOffers = await offerExpiry.ProcessExpiredOffersAsync(CancellationToken.None);
                Assert.True(expiredOffers >= 1);
            }

            // Reset clock to wall-clock time so JwtBearer nbf/exp validation aligns with issued tokens
            clock.CurrentNow = DateTimeOffset.UtcNow;

            // 1. Expired offer is excluded from discovery results
            using var recClient2 = factory2.CreateClient();
            recClient2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var discoveryResp = await recClient2.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrgId}&latitude=6.9271&longitude=79.8612&radiusKm=10");
            Assert.Equal(HttpStatusCode.OK, discoveryResp.StatusCode);
            var discoveryJson = await discoveryResp.Content.ReadFromJsonAsync<JsonElement>();
            var items = discoveryJson.GetProperty("items").EnumerateArray().ToList();
            Assert.DoesNotContain(items, item => item.GetProperty("offerId").GetGuid() == offer.Id);

            // 2. Non-admin cannot access reconciliation diagnostics -> 403 Forbidden
            Assert.Equal(HttpStatusCode.Forbidden, (await recClient2.GetAsync("/api/v1/admin/inventory/reconciliation")).StatusCode);

            // 3. Admin reconciliation diagnostics reports 0 discrepancies when balanced
            using var adminClient2 = factory2.CreateClient();
            var adminLogin2 = await adminClient2.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
            adminClient2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                (await adminLogin2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!);

            var cleanResp = await adminClient2.GetAsync("/api/v1/admin/inventory/reconciliation");
            Assert.Equal(HttpStatusCode.OK, cleanResp.StatusCode);
            var cleanReport = (await cleanResp.Content.ReadFromJsonAsync<InventoryReconciliationReport>())!;
            Assert.DoesNotContain(cleanReport.Discrepancies, d => d.OfferId == offer.Id);

            // 4. Inject artificial drift on offer.ReservedQuantity -> reconciliation detects exact OfferId discrepancy
            using (var scope = factory2.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().FoodOffers
                    .Where(o => o.Id == offer.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.ReservedQuantity, 2m));
            }

            var driftResp = await adminClient2.GetAsync("/api/v1/admin/inventory/reconciliation");
            Assert.Equal(HttpStatusCode.OK, driftResp.StatusCode);
            var driftReport = (await driftResp.Content.ReadFromJsonAsync<InventoryReconciliationReport>())!;
            Assert.Contains(driftReport.Discrepancies, d => d.OfferId == offer.Id && d.OfferReservedQuantity == 2m && d.ActiveClaimReservedQuantity == 0m);

            // Cleanup inside factory2
            using (var scope = factory2.Services.CreateScope())
            {
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                await claimsDb.ClaimOutboxEvents.Where(e => e.ClaimId == claimId).ExecuteDeleteAsync();
                await claimsDb.ClaimAuditRecords.Where(a => a.ClaimId == claimId).ExecuteDeleteAsync();
                await claimsDb.InventoryReservations.Where(r => r.ClaimId == claimId).ExecuteDeleteAsync();
                await claimsDb.Claims.Where(c => c.Id == claimId).ExecuteDeleteAsync();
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

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateFactory(
        CapturingSender sender,
        MutableTimeProvider clock,
        string tempStorageRoot)
        => new FoodLoopApiFactory(fixture).WithWebHostBuilder(builder =>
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
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        });

    private static async Task<OrganizationSummaryResponse> CreateAndVerifyOrgAsync(
        HttpClient memberClient,
        HttpClient adminClient,
        string name)
    {
        var org = (await (await memberClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            name,
            OrganizationType.Recipient,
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Reconcile User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
