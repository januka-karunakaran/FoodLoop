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
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersSafetyAndDraftEditIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task SafetyAndDraftEdits_ShouldPersistAndPreserveDonorValuesInPostgres()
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
            await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
        }

        using var donorClient = factory.CreateClient();
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"sf-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

        var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Safety Donor {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "SF-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            org.Id,
            "Initial Bakery Surplus",
            "Assorted rolls",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Loaf,
            12m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

        var now = DateTimeOffset.UtcNow;

        // 1. Set pickup metadata first
        Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/pickup",
            new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "25 Main St", "Colombo", "Colombo", 6.9271, 79.8612))).StatusCode);

        // 2. Set donor-declared safety details
        const string allergenText = "Contains wheat gluten, dairy, and trace sesame.";
        const string handlingText = "Store cool and dry; consume within 12 hours.";

        var safetyResp = await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/safety",
            new UpdateOfferSafetyDetailsRequest(
                StorageCondition.Ambient,
                allergenText,
                handlingText,
                now.AddHours(-1),
                now.AddHours(10),
                DonorSafetyAttestationConfirmed: true));
        Assert.Equal(HttpStatusCode.OK, safetyResp.StatusCode);
        var withSafety = (await safetyResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.True(withSafety.HasSafetyDetails);
        Assert.Equal(allergenText, withSafety.AllergenInfo);
        Assert.Equal(handlingText, withSafety.HandlingNotes);

        // 3. Edit draft title and quantity -> preserves pickup & donor safety values verbatim
        var editResp = await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}",
            new UpdateOfferDraftRequest(
                "Updated Bakery Surplus",
                "Sourdough & wholewheat loaves",
                FoodCategory.BakeryAndPastry,
                MeasurementUnit.Kilogram,
                14.500m));
        Assert.Equal(HttpStatusCode.OK, editResp.StatusCode);
        var edited = (await editResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.Equal("Updated Bakery Surplus", edited.Title);
        Assert.Equal(14.500m, edited.TotalQuantity);
        Assert.True(edited.HasValidPickupLocationAndWindow);
        Assert.True(edited.HasSafetyDetails);
        Assert.Equal(allergenText, edited.AllergenInfo);
        Assert.Equal(handlingText, edited.HandlingNotes);

        // 4. Cross-tenant user cannot edit safety details -> 403 Forbidden
        using var outsiderClient = factory.CreateClient();
        var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"sf-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/safety",
            new UpdateOfferSafetyDetailsRequest(StorageCondition.Ambient, "Other", null, null, now.AddHours(5), true))).StatusCode);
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
