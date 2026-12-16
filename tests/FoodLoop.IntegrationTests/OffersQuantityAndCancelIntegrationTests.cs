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
public sealed class OffersQuantityAndCancelIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task QuantityAdjustmentAndCancel_ShouldEnforceReservedConstraintsAndPersistReason()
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
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"qc-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

        var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"QC Donor {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "QC-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            org.Id,
            "Fruit Crates",
            "Mangoes",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            10.000m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

        // Simulate published + 4.000 kg reserved directly in DB
        using (var scope = factory.Services.CreateScope())
        {
            var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
            var entity = await offersDb.FoodOffers.SingleAsync(o => o.Id == offer.Id);
            entity.Publish(DateTimeOffset.UtcNow);
            entity.AllocateReservation(4.000m, DateTimeOffset.UtcNow);
            await offersDb.SaveChangesAsync();
        }

        // 1. Reducing below 4.000 kg -> 409 Conflict
        var belowReservedResp = await donorClient.PatchAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/quantity",
            new AdjustOfferQuantityRequest(3.500m));
        Assert.Equal(HttpStatusCode.Conflict, belowReservedResp.StatusCode);

        // 2. Reducing to exact 4.000 kg -> 200 OK & FullyReserved
        var exactReservedResp = await donorClient.PatchAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/quantity",
            new AdjustOfferQuantityRequest(4.000m));
        Assert.Equal(HttpStatusCode.OK, exactReservedResp.StatusCode);
        var adjusted = (await exactReservedResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.Equal(FoodOfferStatus.FullyReserved, adjusted.Status);
        Assert.Equal(0m, adjusted.AvailableQuantity);

        // 3. Cancel without reason -> 400 BadRequest
        var emptyCancelResp = await donorClient.PostAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/cancel",
            new CancelOfferRequest("   "));
        Assert.Equal(HttpStatusCode.BadRequest, emptyCancelResp.StatusCode);

        // 4. Cancel with reason -> 200 OK & Cancelled
        var cancelResp = await donorClient.PostAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/cancel",
            new CancelOfferRequest("Refrigeration unit failure."));
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        var cancelled = (await cancelResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.Equal(FoodOfferStatus.Cancelled, cancelled.Status);
        Assert.Equal("Refrigeration unit failure.", cancelled.CancellationReason);

        // 5. Adjusting quantity after cancellation -> 409 Conflict
        var postCancelResp = await donorClient.PatchAsJsonAsync(
            $"/api/v1/offers/{offer.Id}/quantity",
            new AdjustOfferQuantityRequest(10m));
        Assert.Equal(HttpStatusCode.Conflict, postCancelResp.StatusCode);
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
