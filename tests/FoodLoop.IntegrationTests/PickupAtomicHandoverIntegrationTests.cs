using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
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
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PickupAtomicHandoverIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task CompleteHandoverEndpoint_ReconcilesPartialInventory_LinksTrace_AndRollsBackOnFailure()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-pickup-comp-{Guid.NewGuid():N}");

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
            var adminEmail = $"pcomp-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"pcomp-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, "Comp Donor", OrganizationType.Donor);

            using var recipientClient = factory.CreateClient();
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"pcomp-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, "Comp Recipient", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Comp Bread", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(5), now.AddHours(3), now.AddHours(4), "66 Comp Ave", "Colombo", "Western", 6.9271, 79.8612, now);
            offer.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, now.AddHours(6), true, now);
            offer.Publish(now);

            using (var scope = factory.Services.CreateScope())
            {
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                offersDb.FoodOffers.Add(offer);
                await offersDb.SaveChangesAsync();

                var traceService = scope.ServiceProvider.GetRequiredService<ISafetyTraceService>();
                Assert.True((await traceService.RegisterOfferTraceAsync(offer.Id, donorOrg.Id, Guid.NewGuid(), "BATCH-COMP-1", CancellationToken.None)).IsSuccess);
            }

            try
            {
                var claim = (await (await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(offer.Id, recOrg.Id, 3m, "Loaf"))).Content.ReadFromJsonAsync<ClaimResponse>())!;
                Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/claims/{claim.Id}/approve", null)).StatusCode);

                var pickup = (await (await recipientClient.PostAsJsonAsync("/api/v1/pickups", new InitializePickupRequest(claim.Id)))
                    .Content.ReadFromJsonAsync<PickupResponse>())!;

                // Record partial collected quantity (2 of 3) + dual confirmation
                Assert.Equal(HttpStatusCode.OK, (await recipientClient.PutAsJsonAsync(
                    $"/api/v1/pickups/{pickup.Id}/collected-quantity",
                    new RecordCollectedQuantityRequest(2m, "One loaf squashed"))).StatusCode);

                Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/pickups/{pickup.Id}/confirm-donor", null)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await recipientClient.PostAsync($"/api/v1/pickups/{pickup.Id}/confirm-recipient", null)).StatusCode);

                // Complete handover -> 200 OK
                var completeResp = await donorClient.PostAsync($"/api/v1/pickups/{pickup.Id}/complete", null);
                Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);
                var completed = (await completeResp.Content.ReadFromJsonAsync<PickupResponse>())!;
                Assert.Equal(PickupStatus.Completed, completed.Status);

                // Verify inventory reconciliation (5 - 3 + 1 released = 3 available), Claim=Collected, SafetyTrace linked
                using (var scope = factory.Services.CreateScope())
                {
                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                    var safetyDb = scope.ServiceProvider.GetRequiredService<SafetyDbContext>();

                    var updatedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                    Assert.Equal(3m, updatedOffer.AvailableQuantity);
                    Assert.Equal(2m, updatedOffer.ReservedQuantity);

                    var updatedClaim = await claimsDb.Claims.AsNoTracking().SingleAsync(c => c.Id == claim.Id);
                    Assert.Equal(ClaimStatus.Collected, updatedClaim.Status);

                    var trace = await safetyDb.OfferTraceLinks.AsNoTracking().SingleAsync(t => t.OfferId == offer.Id);
                    Assert.Equal(pickup.Id, trace.CollectionId);
                }

                // Second complete call -> 409 Conflict (already Completed)
                Assert.Equal(HttpStatusCode.Conflict, (await donorClient.PostAsync($"/api/v1/pickups/{pickup.Id}/complete", null)).StatusCode);

                // Verify transaction rollback when claim completion fails:
                // Create second claim+pickup, mark claim CancelledByDonor directly in DB, then attempt /complete -> 409 Conflict & Pickup stays Scheduled
                var claim2 = (await (await recipientClient.PostAsJsonAsync(
                    "/api/v1/claims",
                    new CreateClaimRequest(offer.Id, recOrg.Id, 1m, "Loaf"))).Content.ReadFromJsonAsync<ClaimResponse>())!;
                Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/claims/{claim2.Id}/approve", null)).StatusCode);

                var pickup2 = (await (await recipientClient.PostAsJsonAsync("/api/v1/pickups", new InitializePickupRequest(claim2.Id)))
                    .Content.ReadFromJsonAsync<PickupResponse>())!;
                Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/pickups/{pickup2.Id}/confirm-donor", null)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await recipientClient.PostAsync($"/api/v1/pickups/{pickup2.Id}/confirm-recipient", null)).StatusCode);

                using (var scope = factory.Services.CreateScope())
                {
                    var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                    await claimsDb.Claims
                        .Where(c => c.Id == claim2.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, ClaimStatus.CancelledByDonor));
                }

                Assert.Equal(HttpStatusCode.Conflict, (await donorClient.PostAsync($"/api/v1/pickups/{pickup2.Id}/complete", null)).StatusCode);

                using (var scope = factory.Services.CreateScope())
                {
                    var pickupDb = scope.ServiceProvider.GetRequiredService<PickupDbContext>();
                    var rolledBackPickup = await pickupDb.Pickups.AsNoTracking().SingleAsync(p => p.Id == pickup2.Id);
                    Assert.Equal(PickupStatus.Scheduled, rolledBackPickup.Status);
                    Assert.Null(rolledBackPickup.CompletedAtUtc);
                }
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var pickupDb = scope.ServiceProvider.GetRequiredService<PickupDbContext>();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var safetyDb = scope.ServiceProvider.GetRequiredService<SafetyDbContext>();
                var claimIds = await claimsDb.Claims.Where(c => c.OfferId == offer.Id).Select(c => c.Id).ToListAsync();
                if (claimIds.Count > 0)
                {
                    await pickupDb.PickupAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await pickupDb.Pickups.Where(p => claimIds.Contains(p.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimOutboxEvents.Where(e => claimIds.Contains(e.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.InventoryReservations.Where(r => claimIds.Contains(r.ClaimId)).ExecuteDeleteAsync();
                }
                var traceIds = await safetyDb.OfferTraceLinks.Where(t => t.OfferId == offer.Id).Select(t => t.Id).ToListAsync();
                if (traceIds.Count > 0)
                {
                    await safetyDb.SafetyTraceEvents.Where(e => traceIds.Contains(e.TraceLinkId)).ExecuteDeleteAsync();
                    await safetyDb.OfferTraceLinks.Where(t => t.OfferId == offer.Id).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Comp User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
