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
public sealed class DiscoveryVisibilityIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task DiscoveryEndpoint_RequiresVerifiedRecipient_AndExcludesExpiredDraftCancelledUnavailableOffers()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-vis-{Guid.NewGuid():N}");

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
            var adminEmail = $"dv-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            // Verified Donor setup
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"dv-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var donorOrg = await CreateAndVerifyOrgAsync(donorClient, adminClient, $"DV Donor {Guid.NewGuid():N}", OrganizationType.Donor);

            // Unverified Recipient & Verified Recipient setup
            using var recipientClient = factory.CreateClient();
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"dv-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var unverifiedRecOrg = (await (await recipientClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"DV Unverified {Guid.NewGuid():N}",
                OrganizationType.Recipient,
                "DV-U1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;
            var verifiedRecOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"DV Verified {Guid.NewGuid():N}", OrganizationType.Recipient);

            // Unauthenticated -> 401
            using var anonClient = factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={verifiedRecOrg.Id}")).StatusCode);

            // Unverified recipient -> 403
            Assert.Equal(HttpStatusCode.Forbidden, (await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={unverifiedRecOrg.Id}")).StatusCode);

            // Donor org used as recipient -> 403
            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={donorOrg.Id}")).StatusCode);

            // Seed offers directly in OffersDbContext: 1 Published active, 1 Draft, 1 Cancelled, 1 Expired, 1 FullyReserved
            var now = DateTimeOffset.UtcNow;
            var visibleOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Visible Meals", "Hot meals", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
            visibleOffer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            visibleOffer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
            visibleOffer.Publish(now);

            var draftOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Hidden Draft", "Draft", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            var cancelledOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Hidden Cancelled", "Cancelled", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            cancelledOffer.CancelWithReason("No longer available", now);

            var expiredOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Hidden Expired", "Expired", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            expiredOffer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            expiredOffer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
            expiredOffer.Publish(now);
            expiredOffer.MarkExpired(now);

            var fullOffer = FoodOffer.CreateDraft(donorOrg.Id, Guid.NewGuid(), "Hidden Full", "Full", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);
            fullOffer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            fullOffer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
            fullOffer.Publish(now);
            fullOffer.AllocateReservation(5m, now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(visibleOffer, draftOffer, cancelledOffer, expiredOffer, fullOffer);
                await db.SaveChangesAsync();
            }

            try
            {
                var resp = await recipientClient.GetAsync($"/api/v1/discovery/offers?recipientOrganizationId={verifiedRecOrg.Id}");
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                var payload = (await resp.Content.ReadFromJsonAsync<DiscoverOffersResponse>())!;
                Assert.Contains(payload.Items, i => i.OfferId == visibleOffer.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == draftOffer.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == cancelledOffer.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == expiredOffer.Id);
                Assert.DoesNotContain(payload.Items, i => i.OfferId == fullOffer.Id);
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(visibleOffer, draftOffer, cancelledOffer, expiredOffer, fullOffer);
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
            fullName = "Discovery Tester",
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
