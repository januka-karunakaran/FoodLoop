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
public sealed class DiscoveryCategoryQuantityIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task DiscoveryCategoryAndQuantityFilters_CombineWithGeospatialRadiusAndRequireExplicitUnit()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-cat-{Guid.NewGuid():N}");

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

            using var adminClient = factory.CreateClient();
            var adminEmail = $"dc-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"dc-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"DC Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var donorOrgId = Guid.NewGuid();
            var matching = CreatePublishedOffer(donorOrgId, "12 Loaves", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 12m, 6.9300, 79.8600, now);
            var tooSmall = CreatePublishedOffer(donorOrgId, "3 Loaves", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 3m, 6.9300, 79.8600, now);
            var wrongCategory = CreatePublishedOffer(donorOrgId, "12kg Veg", FoodCategory.FreshProduce, MeasurementUnit.Kilogram, 12m, 6.9300, 79.8600, now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(matching, tooSmall, wrongCategory);
                await db.SaveChangesAsync();
            }

            try
            {
                // Quantity without explicit unit -> 400 Bad Request
                Assert.Equal(HttpStatusCode.BadRequest, (await recipientClient.GetAsync(
                    $"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&minAvailableQuantity=5")).StatusCode);

                // Combined predicates: radius=5000 + BakeryAndPastry + Loaf + [5, 20] -> returns only 'matching'
                var resp = await recipientClient.GetAsync(
                    $"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&category=BakeryAndPastry&unit=Loaf&minAvailableQuantity=5&maxAvailableQuantity=20");
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                var payload = (await resp.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.Contains(payload.Items, i => i.OfferId == matching.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == tooSmall.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == wrongCategory.Id);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(matching, tooSmall, wrongCategory);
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

    private static FoodOffer CreatePublishedOffer(
        Guid donorOrgId,
        string title,
        FoodCategory category,
        MeasurementUnit unit,
        decimal qty,
        double lat,
        double lon,
        DateTimeOffset now)
    {
        var offer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), title, "Desc", category, unit, qty, now);
        offer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", lat, lon, now);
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
            fullName = "Filter Tester",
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
