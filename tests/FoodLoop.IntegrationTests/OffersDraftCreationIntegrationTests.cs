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
public sealed class OffersDraftCreationIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task CreateOfferDraft_ShouldAllowDonorOwner_AndBlockCrossTenantCollectorAndRecipientOrgs()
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

        // 1. Donor A Owner creates Donor Org A and creates an offer draft -> 201 Created
        using var donorAClient = factory.CreateClient();
        var donorAToken = await RegisterVerifyAndLoginAsync(donorAClient, sender, $"off-donora-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorAToken);
        var donorOrgA = (await (await donorAClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Donor A {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "DA-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var createOfferResp = await donorAClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            donorOrgA.Id,
            "Fresh Vegetable Crates",
            "Carrots and beans",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            18.500m));
        Assert.Equal(HttpStatusCode.Created, createOfferResp.StatusCode);
        var offer = (await createOfferResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
        Assert.Equal(FoodOfferStatus.Draft, offer.Status);
        Assert.Equal(18.500m, offer.TotalQuantity);
        Assert.Equal(donorOrgA.Id, offer.DonorOrganizationId);

        // 2. Cross-tenant Donor B Owner cannot create an offer for Donor Org A -> 403 Forbidden
        using var donorBClient = factory.CreateClient();
        var donorBToken = await RegisterVerifyAndLoginAsync(donorBClient, sender, $"off-donorb-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        donorBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorBToken);

        var crossTenantResp = await donorBClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            donorOrgA.Id,
            "Hijacked Offer",
            "Should fail",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            5m));
        Assert.Equal(HttpStatusCode.Forbidden, crossTenantResp.StatusCode);

        // 3. Recipient Org Owner cannot create a donor offer even for their own org -> 403 Forbidden
        var recipOrg = (await (await donorBClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Recip {Guid.NewGuid():N}",
            OrganizationType.Recipient,
            "REC-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var recipientOfferResp = await donorBClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            recipOrg.Id,
            "Recipient Offer",
            "Should fail",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            5m));
        Assert.Equal(HttpStatusCode.Forbidden, recipientOfferResp.StatusCode);

        // 4. Collector member of Donor Org A cannot create offers -> 403 Forbidden
        using var collectorClient = factory.CreateClient();
        var collectorEmail = $"off-coll-{Guid.NewGuid():N}@foodloop.lk";
        var collectorToken = await RegisterVerifyAndLoginAsync(collectorClient, sender, collectorEmail, PlatformRole.Collector);
        collectorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", collectorToken);

        using (var scope = factory.Services.CreateScope())
        {
            var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var orgDb = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();
            var collectorAccount = await identityDb.UserAccounts.SingleAsync(u => u.Email == collectorEmail);
            var ownerMembership = await orgDb.Memberships.SingleAsync(m => m.OrganizationId == donorOrgA.Id);

            orgDb.Memberships.Add(OrganizationMembership.CreateMember(
                donorOrgA.Id,
                collectorAccount.Id,
                OrganizationRole.Collector,
                ownerMembership.AccountId,
                DateTimeOffset.UtcNow));
            await orgDb.SaveChangesAsync();
        }

        var collectorOfferResp = await collectorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
            donorOrgA.Id,
            "Collector Offer",
            "Should fail",
            FoodCategory.FreshProduce,
            MeasurementUnit.Kilogram,
            5m));
        Assert.Equal(HttpStatusCode.Forbidden, collectorOfferResp.StatusCode);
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
