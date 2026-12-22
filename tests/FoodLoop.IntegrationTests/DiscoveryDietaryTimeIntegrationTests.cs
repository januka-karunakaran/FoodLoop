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
public sealed class DiscoveryDietaryTimeIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task DiscoveryDietaryAndTimeFilters_ExcludeUnknownAllergensByDefault_AndFilterPickupWindow()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-diet-{Guid.NewGuid():N}");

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
            var adminEmail = $"dd-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"dd-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"DD Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var donorOrgId = Guid.NewGuid();
            var safeOffer = CreatePublishedOffer(donorOrgId, "Wheat Only Bread", "Contains wheat", now.AddHours(1), now.AddHours(4), now);
            var unknownOffer = CreatePublishedOffer(donorOrgId, "Unknown Allergen Bread", "Unknown", now.AddHours(1), now.AddHours(4), now);
            var peanutOffer = CreatePublishedOffer(donorOrgId, "Peanut Cookie", "Contains peanuts", now.AddHours(1), now.AddHours(4), now);
            var lateOffer = CreatePublishedOffer(donorOrgId, "Late Bread", "Contains wheat", now.AddHours(6), now.AddHours(8), now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(safeOffer, unknownOffer, peanutOffer, lateOffer);
                await db.SaveChangesAsync();
            }

            try
            {
                var afterIso = Uri.EscapeDataString(now.AddHours(1.5).ToString("O"));
                var beforeIso = Uri.EscapeDataString(now.AddHours(3.5).ToString("O"));

                // Default (includeUnknownAllergenDisclosures=false): only safeOffer matches
                var respStrict = await recipientClient.GetAsync(
                    $"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&excludeAllergen=Peanuts&pickupAfterUtc={afterIso}&pickupBeforeUtc={beforeIso}");
                Assert.Equal(HttpStatusCode.OK, respStrict.StatusCode);
                var strictPayload = (await respStrict.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.Contains(strictPayload.Items, i => i.OfferId == safeOffer.Id);
                Assert.DoesNotContain(strictPayload.Items, i => i.OfferId == unknownOffer.Id);
                Assert.DoesNotContain(strictPayload.Items, i => i.OfferId == peanutOffer.Id);
                Assert.DoesNotContain(strictPayload.Items, i => i.OfferId == lateOffer.Id);

                // With includeUnknownAllergenDisclosures=true: safeOffer + unknownOffer included, peanutOffer still excluded
                var respPermissive = await recipientClient.GetAsync(
                    $"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&excludeAllergen=Peanuts&includeUnknownAllergenDisclosures=true&pickupAfterUtc={afterIso}&pickupBeforeUtc={beforeIso}");
                Assert.Equal(HttpStatusCode.OK, respPermissive.StatusCode);
                var permissivePayload = (await respPermissive.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.Contains(permissivePayload.Items, i => i.OfferId == safeOffer.Id);
                Assert.Contains(permissivePayload.Items, i => i.OfferId == unknownOffer.Id);
                Assert.DoesNotContain(permissivePayload.Items, i => i.OfferId == peanutOffer.Id);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(safeOffer, unknownOffer, peanutOffer, lateOffer);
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
        string allergenInfo,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        DateTimeOffset now)
    {
        var offer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), title, "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
        offer.SetPickupWindowAndLocation(windowStart, windowEnd, windowEnd.AddHours(1), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
        offer.SetSafetyDetails(StorageCondition.Ambient, allergenInfo, "Keep dry", null, windowEnd.AddHours(2), true, now);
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
            fullName = "Diet Tester",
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
