using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsProfileIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task OrganizationProfile_ShouldAllowOwnerEdits_AndBlockNonMembersAndCollectors()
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
        }

        using var ownerClient = factory.CreateClient();
        var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var createResponse = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Colombo Kitchen {Guid.NewGuid():N}",
            OrganizationType.Donor,
            "CK-2026"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = (await createResponse.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var profileRequest = new UpdateOrganizationProfileRequest(
            "15 Galle Road",
            "Colombo",
            "Colombo",
            "00300",
            "+94 11 234 5678",
            "contact@colombokitchen.lk",
            "Colombo 01-07",
            6.9271,
            79.8612);

        // 1. Owner can update profile metadata
        var updateResponse = await ownerClient.PutAsJsonAsync($"/api/v1/organizations/{created.Id}/profile", profileRequest);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = (await updateResponse.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
        Assert.True(updated.HasCompleteProfileMetadata);
        Assert.Equal("15 Galle Road", updated.AddressLine1);
        Assert.Equal(6.9271, updated.Latitude);

        // 2. Owner can read full profile metadata
        var getResponse = await ownerClient.GetAsync($"/api/v1/organizations/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        // 3. Non-member cannot read or edit organization profile (prevents private address/contact leakage)
        using var outsiderClient = factory.CreateClient();
        var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
        outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

        var outsiderGet = await outsiderClient.GetAsync($"/api/v1/organizations/{created.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, outsiderGet.StatusCode);

        var outsiderPut = await outsiderClient.PutAsJsonAsync($"/api/v1/organizations/{created.Id}/profile", profileRequest);
        Assert.Equal(HttpStatusCode.Forbidden, outsiderPut.StatusCode);

        // 4. Collector member can read profile but cannot edit profile
        using var collectorClient = factory.CreateClient();
        var collectorEmail = $"collector-{Guid.NewGuid():N}@foodloop.lk";
        var collectorToken = await RegisterVerifyAndLoginAsync(collectorClient, sender, collectorEmail, PlatformRole.Collector);
        collectorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", collectorToken);

        using (var scope = factory.Services.CreateScope())
        {
            var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var orgDb = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();
            var collectorAccount = await identityDb.UserAccounts.SingleAsync(u => u.Email == collectorEmail);
            var ownerMembership = await orgDb.Memberships.SingleAsync(m => m.OrganizationId == created.Id);

            orgDb.Memberships.Add(OrganizationMembership.CreateMember(
                created.Id,
                collectorAccount.Id,
                OrganizationRole.Collector,
                ownerMembership.AccountId,
                DateTimeOffset.UtcNow));
            await orgDb.SaveChangesAsync();
        }

        var collectorGet = await collectorClient.GetAsync($"/api/v1/organizations/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, collectorGet.StatusCode);

        var collectorPut = await collectorClient.PutAsJsonAsync($"/api/v1/organizations/{created.Id}/profile", profileRequest);
        Assert.Equal(HttpStatusCode.Forbidden, collectorPut.StatusCode);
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
