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
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ClaimsIdempotencyIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task CreateClaim_WithIdempotencyKey_ReplaysIdenticalPayload_RejectsConflict_AndScopesByRecipient()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-claims-idem-{Guid.NewGuid():N}");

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
            var adminEmail = $"ci-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            using var recClientA = factory.CreateClient();
            var tokenA = await RegisterVerifyAndLoginAsync(recClientA, sender, $"ci-rec-a-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recClientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
            var recOrgA = await CreateAndVerifyOrgAsync(recClientA, adminClient, $"CI Rec A {Guid.NewGuid():N}", OrganizationType.Recipient);

            using var recClientB = factory.CreateClient();
            var tokenB = await RegisterVerifyAndLoginAsync(recClientB, sender, $"ci-rec-b-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recClientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
            var recOrgB = await CreateAndVerifyOrgAsync(recClientB, adminClient, $"CI Rec B {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Idempotent Bread", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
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
                // 1. Initial claim by Recipient A with Idempotency-Key -> 201 Created
                using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims")
                {
                    Content = JsonContent.Create(new CreateClaimRequest(offer.Id, recOrgA.Id, 4m, "Loaf"))
                };
                req1.Headers.Add("Idempotency-Key", "shared-idem-key");
                var resp1 = await recClientA.SendAsync(req1);
                Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
                var claim1 = (await resp1.Content.ReadFromJsonAsync<ClaimResponse>())!;

                // 2. Replay by Recipient A with same key & payload -> 200 OK, X-Idempotency-Replay: true, same Claim.Id
                using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims")
                {
                    Content = JsonContent.Create(new CreateClaimRequest(offer.Id, recOrgA.Id, 4m, "Loaf"))
                };
                req2.Headers.Add("Idempotency-Key", "shared-idem-key");
                var resp2 = await recClientA.SendAsync(req2);
                Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
                Assert.Equal("true", Assert.Single(resp2.Headers.GetValues("X-Idempotency-Replay")));
                var claim2 = (await resp2.Content.ReadFromJsonAsync<ClaimResponse>())!;
                Assert.Equal(claim1.Id, claim2.Id);

                // 3. Conflict by Recipient A with same key & different quantity -> 409 Conflict
                using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims")
                {
                    Content = JsonContent.Create(new CreateClaimRequest(offer.Id, recOrgA.Id, 5m, "Loaf"))
                };
                req3.Headers.Add("Idempotency-Key", "shared-idem-key");
                var resp3 = await recClientA.SendAsync(req3);
                Assert.Equal(HttpStatusCode.Conflict, resp3.StatusCode);

                // 4. Same key used by Recipient B -> 201 Created (different tenant scope)
                using var req4 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims")
                {
                    Content = JsonContent.Create(new CreateClaimRequest(offer.Id, recOrgB.Id, 3m, "Loaf"))
                };
                req4.Headers.Add("Idempotency-Key", "shared-idem-key");
                var resp4 = await recClientB.SendAsync(req4);
                Assert.Equal(HttpStatusCode.Created, resp4.StatusCode);

                // Verify total reserved on offer is 4 + 3 = 7 (not 4 + 4 + 3!)
                using var scope = factory.Services.CreateScope();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var persistedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                Assert.Equal(7m, persistedOffer.ReservedQuantity);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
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
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Idem Tester",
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
