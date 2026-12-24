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
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PickupWindowSchedulingIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task PickupSchedulingEndpoints_EnforcePartyAuth_ValidWindows_AndRescheduling()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-pickup-win-{Guid.NewGuid():N}");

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
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"pwin-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }
            var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!);

            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"pwin-don-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, $"PWin Donor {Guid.NewGuid():N}", OrganizationType.Donor);

            using var recipientClient = factory.CreateClient();
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"pwin-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"PWin Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            using var unrelatedClient = factory.CreateClient();
            var unrelToken = await RegisterVerifyAndLoginAsync(unrelatedClient, sender, $"pwin-unrel-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            unrelatedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", unrelToken);
            await CreateAndVerifyOrgAsync(unrelatedClient, adminClient, $"PWin Unrelated {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Scheduled Loaves", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            offer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);
            offer.Publish(now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.Add(offer);
                await db.SaveChangesAsync();
            }

            try
            {
                var claim = (await (await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(offer.Id, recOrg.Id, 4m, "Loaf"))).Content.ReadFromJsonAsync<ClaimResponse>())!;
                Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/claims/{claim.Id}/approve", null)).StatusCode);

                // 1. Unrelated user -> 403 Forbidden
                Assert.Equal(HttpStatusCode.Forbidden, (await unrelatedClient.PostAsJsonAsync("/api/v1/pickups", new InitializePickupRequest(claim.Id))).StatusCode);

                // 2. Invalid window exceeding claim deadline -> 409 Conflict
                Assert.Equal(HttpStatusCode.Conflict, (await recipientClient.PostAsJsonAsync(
                    "/api/v1/pickups",
                    new InitializePickupRequest(claim.Id, now.AddMinutes(10), now.AddHours(5)))).StatusCode);

                // 3. Valid initialization -> 201 Created
                var createResp = await recipientClient.PostAsJsonAsync(
                    "/api/v1/pickups",
                    new InitializePickupRequest(claim.Id, now.AddMinutes(15), now.AddHours(2)));
                Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
                var pickup = (await createResp.Content.ReadFromJsonAsync<PickupResponse>())!;

                // 4. Donor reschedules within claim deadline -> 200 OK
                var newStart = now.AddMinutes(30);
                var newEnd = now.AddHours(2).AddMinutes(30);
                var reschedResp = await donorClient.PutAsJsonAsync(
                    $"/api/v1/pickups/{pickup.Id}/window",
                    new ReschedulePickupWindowRequest(newStart, newEnd));
                Assert.Equal(HttpStatusCode.OK, reschedResp.StatusCode);
                var rescheduled = (await reschedResp.Content.ReadFromJsonAsync<PickupResponse>())!;
                Assert.Equal(newStart, rescheduled.ScheduledStartUtc);
                Assert.Equal(newEnd, rescheduled.ScheduledEndUtc);

                // 5. Unrelated user cannot view or reschedule -> 403 Forbidden
                Assert.Equal(HttpStatusCode.Forbidden, (await unrelatedClient.GetAsync($"/api/v1/pickups/{pickup.Id}")).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await unrelatedClient.PutAsJsonAsync($"/api/v1/pickups/{pickup.Id}/window", new ReschedulePickupWindowRequest(newStart, newEnd))).StatusCode);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var pickupDb = scope.ServiceProvider.GetRequiredService<PickupDbContext>();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var claimIds = await claimsDb.Claims.Where(c => c.OfferId == offer.Id).Select(c => c.Id).ToListAsync();
                if (claimIds.Count > 0)
                {
                    await pickupDb.PickupAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await pickupDb.Pickups.Where(p => claimIds.Contains(p.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimOutboxEvents.Where(e => claimIds.Contains(e.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.InventoryReservations.Where(r => claimIds.Contains(r.ClaimId)).ExecuteDeleteAsync();
                }
                await claimsDb.Claims.Where(c => c.OfferId == offer.Id).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "PickupWin User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
