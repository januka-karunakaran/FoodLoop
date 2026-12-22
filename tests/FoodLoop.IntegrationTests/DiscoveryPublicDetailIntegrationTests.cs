using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DiscoveryPublicDetailIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task PublicDetailEndpoint_MasksPrivateAddressAndContact_ForAnonymousAndUnrelatedUsers_AndHidesDrafts()
    {
        var sender = new CapturingSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(sender);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<DiscoveryDbContext>().Database.MigrateAsync();
        }

        var now = DateTimeOffset.UtcNow;
        var donorOrgId = Guid.NewGuid();
        var publishedOffer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), "Public Detail Meals", "Fresh meals", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
        publishedOffer.SetPickupWindowAndLocation(now.AddMinutes(30), now.AddHours(3), now.AddHours(4), "99 Secret Private Lane", "Colombo", "Colombo 01", 6.92719, 79.86129, now);
        publishedOffer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
        publishedOffer.Publish(now);

        var draftOffer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), "Secret Draft", "Draft", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 5m, now);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            db.FoodOffers.AddRange(publishedOffer, draftOffer);
            await db.SaveChangesAsync();
        }

        try
        {
            using var anonClient = factory.CreateClient();
            using var unrelatedClient = factory.CreateClient();
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var unrelatedToken = await RegisterVerifyAndLoginAsync(unrelatedClient, sender, $"unrelated-{suffix}@foodloop.lk");
            unrelatedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", unrelatedToken);

            foreach (var client in new[] { anonClient, unrelatedClient })
            {
                var resp = await client.GetAsync($"/api/v1/discovery/offers/{publishedOffer.Id}?originLatitude=6.92&originLongitude=79.86");
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                var rawJson = await resp.Content.ReadAsStringAsync();

                Assert.DoesNotContain("99 Secret Private Lane", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("pickupAddress", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("createdByAccountId", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"privateAddressAndContactMasked\":true", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"platformCertifiesFoodSafety\":false", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"approximateLatitude\":6.93", rawJson, StringComparison.OrdinalIgnoreCase);

                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/discovery/offers/{draftOffer.Id}")).StatusCode);
            }
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            db.FoodOffers.RemoveRange(publishedOffer, draftOffer);
            await db.SaveChangesAsync();
        }
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Unrelated User",
            password = "StrongPassword#2026!",
            role = PlatformRole.Donor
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
