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
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ClaimsDuplicateAndConservationRaceIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task ConcurrentDuplicateRequests_AndAllocationReleaseRaces_NeverDuplicateReservesAndConserveQuantity()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-claims-race-{Guid.NewGuid():N}");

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
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"race-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var recToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"race-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recToken);
            var recipientOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"Race Recipient {Guid.NewGuid():N}");

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Race Loaves", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(10), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
            offer.Publish(now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.Add(offer);
                await db.SaveChangesAsync();
            }

            try
            {
                // 1. 6 simultaneous duplicate requests with the exact same Idempotency-Key -> only 1 reserve of 3 Loaves
                const int duplicateCount = 6;
                var idemKey = $"race-dup-{Guid.NewGuid():N}";
                var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                var dupTasks = Enumerable.Range(0, duplicateCount).Select(async _ =>
                {
                    await startGate.Task;
                    using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims")
                    {
                        Content = JsonContent.Create(new CreateClaimRequest(offer.Id, recipientOrg.Id, 3m, "Loaf"))
                    };
                    req.Headers.Add("Idempotency-Key", idemKey);
                    return await recipientClient.SendAsync(req);
                }).ToArray();

                startGate.SetResult();
                var dupResponses = await Task.WhenAll(dupTasks);

                var claimIdsReturned = new HashSet<Guid>();
                foreach (var resp in dupResponses)
                {
                    Assert.True(
                        resp.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
                        $"Unexpected status code {(int)resp.StatusCode} for concurrent duplicate idempotent claim.");
                    var body = (await resp.Content.ReadFromJsonAsync<ClaimResponse>())!;
                    claimIdsReturned.Add(body.Id);
                }

                Assert.Single(claimIdsReturned);

                using (var scope = factory.Services.CreateScope())
                {
                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

                    var persistedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                    Assert.Equal(3m, persistedOffer.ReservedQuantity);
                    Assert.Equal(7m, persistedOffer.AvailableQuantity);
                    Assert.Equal(10m, persistedOffer.TotalQuantity);

                    var persistedClaims = await claimsDb.Claims.AsNoTracking().Where(c => c.OfferId == offer.Id).ToListAsync();
                    Assert.Single(persistedClaims);
                    var reservations = await claimsDb.InventoryReservations.AsNoTracking().Where(r => r.OfferId == offer.Id).ToListAsync();
                    Assert.Single(reservations);
                }

                // 2. Concurrent allocation + cancellation/release race across independent scopes -> strict quantity conservation
                var actorId = Guid.NewGuid();
                var raceGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                var allocTasks = Enumerable.Range(0, 4).Select(async _ =>
                {
                    await raceGate.Task;
                    using var scope = factory.Services.CreateScope();
                    var store = scope.ServiceProvider.GetRequiredService<IOfferInventoryReservationStore>();
                    return await store.AllocateWithRowLockAsync(offer.Id, 2m, "Loaf", actorId, DateTimeOffset.UtcNow, CancellationToken.None);
                });

                var releaseTasks = Enumerable.Range(0, 3).Select(async _ =>
                {
                    await raceGate.Task;
                    using var scope = factory.Services.CreateScope();
                    var store = scope.ServiceProvider.GetRequiredService<IOfferInventoryReservationStore>();
                    return await store.ReleaseWithRowLockAsync(offer.Id, 1m, actorId, DateTimeOffset.UtcNow, CancellationToken.None);
                });

                raceGate.SetResult();
                var allocResults = await Task.WhenAll(allocTasks);
                var releaseResults = await Task.WhenAll(releaseTasks);

                var netAllocated = allocResults.Count(r => r.IsSuccess) * 2m;
                var netReleased = releaseResults.Count(r => r.IsSuccess) * 1m;
                var expectedReserved = 3m + netAllocated - netReleased;

                using (var scope = factory.Services.CreateScope())
                {
                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    var finalOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                    Assert.Equal(expectedReserved, finalOffer.ReservedQuantity);
                    Assert.Equal(finalOffer.TotalQuantity, finalOffer.AvailableQuantity + finalOffer.ReservedQuantity + finalOffer.CollectedQuantity);
                    Assert.InRange(finalOffer.ReservedQuantity, 0m, finalOffer.TotalQuantity);
                }
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var claimIds = await claimsDb.Claims.Where(c => c.OfferId == offer.Id).Select(c => c.Id).ToListAsync();
                if (claimIds.Count > 0)
                {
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "Race Test User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
