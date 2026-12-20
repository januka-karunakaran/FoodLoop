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
using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersSafetyListingPolicyIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OfferEditAndPublish_ShouldRejectRestrictedListingsAndAllowPermittedListings()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-slp-{Guid.NewGuid():N}");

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
            var adminEmail = $"osp-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            // Configure listing policies: Dairy prohibited; PreparedMeals blocks "shellfish"
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync(
                "/api/v1/admin/safety/listing-policies/categories/DAIRY_CHILLED",
                new UpsertCategoryListingPolicyRequest(false, null, "Dairy temporarily prohibited."))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync(
                "/api/v1/admin/safety/listing-policies/categories/PREPARED_MEALS",
                new UpsertCategoryListingPolicyRequest(true, "shellfish", null))).StatusCode);

            // Verified Donor setup
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"osp-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

            var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Policy Donor {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "PD-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/profile",
                new UpdateOrganizationProfileRequest("10 Rd", "Colombo", "Colombo", "00100", "+94 11 111 2222", "pd@donor.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

            var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(pdfBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", "cert.pdf");
            Assert.Equal(HttpStatusCode.Created, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("OK"))).StatusCode);

            // Create draft offer
            var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id, "Vegetable Rice", "Freshly cooked", FoodCategory.PreparedMeals, MeasurementUnit.Portion, 10m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

            // 1. Editing draft to prohibited category (DAIRY_CHILLED) -> 400 BadRequest
            Assert.Equal(HttpStatusCode.BadRequest, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}",
                new UpdateOfferDraftRequest("Yogurt Cups", "Chilled", FoodCategory.DairyAndChilled, MeasurementUnit.Pack, 10m))).StatusCode);

            // 2. Editing draft with prohibited keyword ("shellfish") -> 400 BadRequest
            Assert.Equal(HttpStatusCode.BadRequest, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}",
                new UpdateOfferDraftRequest("Shrimp Shellfish Curry", "Fresh", FoodCategory.PreparedMeals, MeasurementUnit.Portion, 10m))).StatusCode);

            // 3. Complete pickup & safety on permitted listing and publish -> 200 OK
            var now = DateTimeOffset.UtcNow;
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/pickup",
                new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Rd", "Colombo", "Colombo", 6.9271, 79.8612))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/safety",
                new UpdateOfferSafetyDetailsRequest(StorageCondition.HotHeld, "Contains soy", "Keep hot", now.AddMinutes(-15), now.AddHours(6), true))).StatusCode);

            var pubResp = await donorClient.PostAsync($"/api/v1/offers/{offer.Id}/publish", null);
            Assert.Equal(HttpStatusCode.OK, pubResp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }

            try
            {
                using var cleanupScope = new FoodLoopApiFactory(fixture).Services.CreateScope();
                var safetyDb = cleanupScope.ServiceProvider.GetRequiredService<SafetyDbContext>();
                await safetyDb.ListingPolicyRules.ExecuteDeleteAsync();
                await safetyDb.PolicySettings.ExecuteDeleteAsync();
            }
            catch
            {
                // Best-effort cleanup if factory initialization failed.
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
