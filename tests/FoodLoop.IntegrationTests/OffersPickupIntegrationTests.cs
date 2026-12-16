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
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersPickupIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task UpdateOfferPickup_ShouldPersistValidWindowAndLocation_AndRejectInvalidInputsOrCrossTenant()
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
        }

        using var donorClient = factory.CreateClient();
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"pk-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

        var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Pickup Donor {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "PK-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            org.Id,
            "Morning Pastries",
            "Croissants",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Pack,
            10m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

        var now = DateTimeOffset.UtcNow;

        // 1. Invalid coordinates -> 400 BadRequest
        var badCoordsResp = await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/pickup",
            new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Main St", "Colombo", "Colombo", 95.0, 79.8));
        Assert.Equal(HttpStatusCode.BadRequest, badCoordsResp.StatusCode);

        // 2. Past pickup window -> 400 BadRequest
        var pastWindowResp = await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/pickup",
            new UpdateOfferPickupRequest(now.AddHours(-3), now.AddHours(-1), now.AddHours(1), "10 Main St", "Colombo", "Colombo", 6.9271, 79.8612));
        Assert.Equal(HttpStatusCode.BadRequest, pastWindowResp.StatusCode);

        // 3. Valid pickup window and coordinates -> 200 OK
        var validResp = await donorClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/pickup",
            new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Main St", "Colombo", "Colombo", 6.9271, 79.8612));
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);
        var updated = (await validResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.True(updated.HasValidPickupLocationAndWindow);
        Assert.Equal(6.9271, updated.PickupLatitude);

        // 4. Cross-tenant user -> 403 Forbidden
        using var outsiderClient = factory.CreateClient();
        var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"pk-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

        var forbiddenResp = await outsiderClient.PutAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/pickup",
            new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Main St", "Colombo", "Colombo", 6.9271, 79.8612));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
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
