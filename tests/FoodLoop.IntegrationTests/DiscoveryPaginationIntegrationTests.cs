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
public sealed class DiscoveryPaginationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task DiscoveryPaginationAndSorting_HandlesPageBoundariesAndRejectsInvalidPageSize()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-page-{Guid.NewGuid():N}");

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
            var adminEmail = $"dp-admin-{Guid.NewGuid():N}@foodloop.lk";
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
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"dp-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"DP Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var donorOrgId = Guid.NewGuid();
            var offers = Enumerable.Range(1, 5)
                .Select(i => CreatePublishedOffer(donorOrgId, $"Paged Offer {i}", i * 5m, now.AddHours(i + 1), now))
                .ToList();

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(offers);
                await db.SaveChangesAsync();
            }

            try
            {
                // Invalid page / pageSize -> 400 Bad Request
                Assert.Equal(HttpStatusCode.BadRequest, (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&page=0")).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&pageSize=101")).StatusCode);

                // Sort by QuantityDesc, pageSize=2 -> page 1 has qty 25, 20; page 2 has 15, 10; page 3 has 5
                var p1 = (await (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&sortBy=QuantityDesc&page=1&pageSize=2")).Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                var p2 = (await (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&sortBy=QuantityDesc&page=2&pageSize=2")).Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                var p3 = (await (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&sortBy=QuantityDesc&page=3&pageSize=2")).Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;

                Assert.Equal(2, p1.Items.Count);
                Assert.Equal(2, p2.Items.Count);
                Assert.True(p1.HasNextPage);
                Assert.True(p2.HasPreviousPage);
                Assert.True(p3.HasPreviousPage);
                Assert.True(p1.Items[0].AvailableQuantity >= p1.Items[1].AvailableQuantity);
                Assert.True(p1.Items[1].AvailableQuantity >= p2.Items[0].AvailableQuantity);

                var lastPage = (await (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=5000&sortBy=QuantityDesc&page={p1.TotalPages}&pageSize=2")).Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.False(lastPage.HasNextPage);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(offers);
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
        decimal qty,
        DateTimeOffset expiresAt,
        DateTimeOffset now)
    {
        var offer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), title, "Desc", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, qty, now);
        offer.SetPickupWindowAndLocation(now.AddMinutes(30), expiresAt.AddMinutes(-30), expiresAt, "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
        offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, expiresAt.AddHours(1), true, now);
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
            fullName = "Page Tester",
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
