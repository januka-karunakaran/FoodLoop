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
public sealed class OffersDetailAndPaginationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OfferDetailAndDonorListing_ShouldPaginateProjectionsAndEnforceOwnership()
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
        var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"pg-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

        var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Paged Donor {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "PG-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var createdIds = new List<Guid>();
        for (var i = 1; i <= 3; i++)
        {
            var resp = await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id,
                $"Surplus Batch {i}",
                $"Description {i}",
                FoodCategory.DryAndPackaged,
                MeasurementUnit.Pack,
                i * 5m));
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var offer = (await resp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
            createdIds.Add(offer.Id);
        }

        // 1. Paginated listing: page 1 (size 2) & page 2 (size 2)
        var page1Resp = await donorClient.GetAsync($"/api/v1/offers/donor/{org.Id}?page=1&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page1Resp.StatusCode);
        var page1 = (await page1Resp.Content.ReadFromJsonAsync<PagedOffersResult<DonorOfferListItem>>())!;
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.TotalPages);

        var page2Resp = await donorClient.GetAsync($"/api/v1/offers/donor/{org.Id}?page=2&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page2Resp.StatusCode);
        var page2 = (await page2Resp.Content.ReadFromJsonAsync<PagedOffersResult<DonorOfferListItem>>())!;
        Assert.Single(page2.Items);

        // 2. Detail endpoint returns full offer for owner
        var detailResp = await donorClient.GetAsync($"/api/v1/offers/{createdIds[0]}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = (await detailResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.Equal("Surplus Batch 1", detail.Title);

        // 3. Cross-tenant user gets 403 Forbidden on both detail and donor listing
        using var outsiderClient = factory.CreateClient();
        var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"pg-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/offers/{createdIds[0]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/offers/donor/{org.Id}?page=1&pageSize=10")).StatusCode);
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
