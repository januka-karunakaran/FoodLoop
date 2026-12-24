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
public sealed class OffersExpiryAndRaceIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OfferExpiryHandler_ReleasesUncollectedClaims_ProtectsCompletedOffers_AndHandlesClaimRaceSafely()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-offer-exp-{Guid.NewGuid():N}");
        var baseNow = DateTimeOffset.UtcNow;
        var clock = new MutableTimeProvider(baseNow);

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
                        services.RemoveAll<TimeProvider>();
                        services.AddSingleton<TimeProvider>(clock);
                    });
                });

            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"oexp-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            using var recipientClient = factory.CreateClient();
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"oexp-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"OExp Recipient {Guid.NewGuid():N}");

            // Offer 1: has an uncollected claim that will expire with the offer
            var offer1 = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Expiring Offer 1", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, baseNow);
            offer1.SetPickupWindowAndLocation(baseNow.AddMinutes(5), baseNow.AddHours(1), baseNow.AddHours(1), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, baseNow);
            offer1.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, baseNow.AddHours(3), true, baseNow);
            offer1.Publish(baseNow);

            // Offer 2: completed via pickup before expiry -> must NOT become Expired
            var offer2 = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Completed Offer 2", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, baseNow);
            offer2.SetPickupWindowAndLocation(baseNow.AddMinutes(5), baseNow.AddHours(1), baseNow.AddHours(1), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, baseNow);
            offer2.SetSafetyDetails(StorageCondition.Ambient, "Wheat", "Keep dry", null, baseNow.AddHours(3), true, baseNow);
            offer2.Publish(baseNow);
            offer2.AllocateReservation(5m, baseNow);
            offer2.MarkCollected(5m, baseNow);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(offer1, offer2);
                await db.SaveChangesAsync();
            }

            try
            {
                var claimResp = await recipientClient.PostAsJsonAsync("/api/v1/claims", new CreateClaimRequest(offer1.Id, recOrg.Id, 4m, "Loaf"));
                Assert.Equal(HttpStatusCode.Created, claimResp.StatusCode);
                var claim = (await claimResp.Content.ReadFromJsonAsync<ClaimResponse>())!;

                // Advance clock past offer1.ExpiresAtUtc (baseNow + 65m) and race ProcessExpiredOffersAsync with a late CreateClaimAsync
                clock.CurrentNow = baseNow.AddMinutes(65);
                var raceGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                var expiryTask = Task.Run(async () =>
                {
                    await raceGate.Task;
                    using var scope = factory.Services.CreateScope();
                    var svc = scope.ServiceProvider.GetRequiredService<IOfferExpiryService>();
                    return await svc.ProcessExpiredOffersAsync(CancellationToken.None);
                });

                var lateClaimTask = Task.Run(async () =>
                {
                    await raceGate.Task;
                    return await recipientClient.PostAsJsonAsync("/api/v1/claims", new CreateClaimRequest(offer1.Id, recOrg.Id, 2m, "Loaf"));
                });

                raceGate.SetResult();
                var expiredOffers = await expiryTask;
                var lateClaimResp = await lateClaimTask;

                Assert.Equal(1, expiredOffers);
                Assert.Equal(HttpStatusCode.Conflict, lateClaimResp.StatusCode);

                using var verifyScope = factory.Services.CreateScope();
                var offersDb = verifyScope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var claimsDb = verifyScope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

                var persisted1 = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer1.Id);
                Assert.Equal(FoodOfferStatus.Expired, persisted1.Status);
                Assert.Equal(0m, persisted1.ReservedQuantity);

                var persistedClaim = await claimsDb.Claims.AsNoTracking().SingleAsync(c => c.Id == claim.Id);
                Assert.Equal(ClaimStatus.Expired, persistedClaim.Status);

                var persisted2 = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer2.Id);
                Assert.Equal(FoodOfferStatus.Completed, persisted2.Status);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var offerIds = new[] { offer1.Id, offer2.Id };
                var claimIds = await claimsDb.Claims.Where(c => offerIds.Contains(c.OfferId)).Select(c => c.Id).ToListAsync();
                if (claimIds.Count > 0)
                {
                    await claimsDb.ClaimOutboxEvents.Where(e => claimIds.Contains(e.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.ClaimAuditRecords.Where(a => claimIds.Contains(a.ClaimId)).ExecuteDeleteAsync();
                    await claimsDb.InventoryReservations.Where(r => claimIds.Contains(r.ClaimId)).ExecuteDeleteAsync();
                }
                await claimsDb.Claims.Where(c => offerIds.Contains(c.OfferId)).ExecuteDeleteAsync();
                await offersDb.OfferAuditRecords.Where(a => offerIds.Contains(a.OfferId)).ExecuteDeleteAsync();
                await offersDb.FoodOffers.Where(o => offerIds.Contains(o.Id)).ExecuteDeleteAsync();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "OfferExpiry User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
