using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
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
public sealed class DiscoveryRadiusQueryIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task DiscoveryRadiusQuery_MatchesKnownGeographicFixtures_AndRejectsInvalidBounds()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-rad-{Guid.NewGuid():N}");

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
                await scope.ServiceProvider.GetRequiredService<DiscoveryDbContext>().Database.MigrateAsync();
            }

            // Admin setup
            using var adminClient = factory.CreateClient();
            var adminEmail = $"dr-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"dr-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"DR Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var donorOrgId = Guid.NewGuid();
            // Pettah (~1.5 km from Colombo Fort 6.9271, 79.8612)
            var pettahOffer = CreatePublishedOffer(donorOrgId, "Pettah Rice", 6.9355, 79.8500, now);
            // Dehiwala (~8.5 km from Colombo Fort)
            var dehiwalaOffer = CreatePublishedOffer(donorOrgId, "Dehiwala Bread", 6.8511, 79.8659, now);
            // Kandy (~95 km from Colombo Fort)
            var kandyOffer = CreatePublishedOffer(donorOrgId, "Kandy Fruit", 7.2906, 80.6337, now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(pettahOffer, dehiwalaOffer, kandyOffer);
                await db.SaveChangesAsync();
            }

            try
            {
                // 1. Bounded input validation -> 400 Bad Request for radius > 100km or incomplete coords
                Assert.Equal(HttpStatusCode.BadRequest, (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=200000")).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271")).StatusCode);

                // 2. 5 km radius around Colombo Fort -> Pettah included, Dehiwala and Kandy excluded
                var resp5km = await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000");
                Assert.Equal(HttpStatusCode.OK, resp5km.StatusCode);
                var payload5km = (await resp5km.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                var pettahItem = Assert.Single(payload5km.Items, i => i.OfferId == pettahOffer.Id);
                Assert.NotNull(pettahItem.DistanceMeters);
                Assert.InRange(pettahItem.DistanceMeters!.Value, 1000, 2500);
                Assert.DoesNotContain(payload5km.Items, i => i.OfferId == dehiwalaOffer.Id);
                Assert.DoesNotContain(payload5km.Items, i => i.OfferId == kandyOffer.Id);

                // 3. 15 km radius -> Pettah + Dehiwala included, Kandy excluded
                var resp15km = await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=15000");
                Assert.Equal(HttpStatusCode.OK, resp15km.StatusCode);
                var payload15km = (await resp15km.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.Contains(payload15km.Items, i => i.OfferId == pettahOffer.Id);
                var dehiwalaItem = Assert.Single(payload15km.Items, i => i.OfferId == dehiwalaOffer.Id);
                Assert.InRange(dehiwalaItem.DistanceMeters!.Value, 7500, 9500);
                Assert.DoesNotContain(payload15km.Items, i => i.OfferId == kandyOffer.Id);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(pettahOffer, dehiwalaOffer, kandyOffer);
                await db.SaveChangesAsync();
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

    private static FoodOffer CreatePublishedOffer(Guid donorOrgId, string title, double lat, double lon, DateTimeOffset now)
    {
        var offer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), title, "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
        offer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "10 St", "City", "District", lat, lon, now);
        offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
        offer.Publish(now);
        return offer;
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
            fullName = "Radius Tester",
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
