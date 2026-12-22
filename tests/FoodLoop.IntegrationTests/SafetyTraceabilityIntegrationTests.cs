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
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class SafetyTraceabilityIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task TraceabilityEndpoints_RecordOnlyRealLinkageEvents_AndNeverInventMissingStages()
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
            await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
        }

        using var donorClient = factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var token = await RegisterVerifyAndLoginAsync(donorClient, sender, $"trace-donor-{suffix}@foodloop.lk");
        donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Trace Bakery {suffix}",
            OrganizationType.Donor,
            $"TRC-{suffix}"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var offerId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();

        // 1. Register offer trace -> only OfferTraceRegistered event exists
        var regTrace = await donorClient.PostAsJsonAsync(
            $"/api/v1/safety/traces/offers/{offerId}",
            new { donorOrganizationId = org.Id, donorBatchReference = "LOT-01" });
        Assert.Equal(HttpStatusCode.Created, regTrace.StatusCode);

        var initialDto = (await regTrace.Content.ReadFromJsonAsync<OfferTraceLinkDto>())!;
        Assert.Equal(offerId, initialDto.OfferId);
        Assert.Equal(org.Id, initialDto.DonorOrganizationId);
        Assert.Equal("LOT-01", initialDto.DonorBatchReference);
        Assert.Null(initialDto.ClaimId);
        Assert.Null(initialDto.CollectionId);
        Assert.Single(initialDto.Events);
        Assert.Equal(SafetyTraceEventType.OfferTraceRegistered, initialDto.Events[0].EventType);

        // 2. Collection before claim -> 409 Conflict
        var premature = await donorClient.PostAsJsonAsync(
            $"/api/v1/safety/traces/offers/{offerId}/collection",
            new { collectionId });
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);

        // 3. Link claim -> 200 OK, 2 events, collection still null
        var claimResp = await donorClient.PostAsJsonAsync(
            $"/api/v1/safety/traces/offers/{offerId}/claim",
            new { claimId });
        Assert.Equal(HttpStatusCode.OK, claimResp.StatusCode);
        var afterClaim = (await claimResp.Content.ReadFromJsonAsync<OfferTraceLinkDto>())!;
        Assert.Equal(claimId, afterClaim.ClaimId);
        Assert.Null(afterClaim.CollectionId);
        Assert.Equal(2, afterClaim.Events.Count);
        Assert.Equal(SafetyTraceEventType.ClaimLinked, afterClaim.Events[1].EventType);

        // 4. Link collection -> 200 OK, 3 events
        var collectionResp = await donorClient.PostAsJsonAsync(
            $"/api/v1/safety/traces/offers/{offerId}/collection",
            new { collectionId });
        Assert.Equal(HttpStatusCode.OK, collectionResp.StatusCode);

        // 5. GET returns exact 3 persisted events
        var getResp = await donorClient.GetAsync($"/api/v1/safety/traces/offers/{offerId}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var finalDto = (await getResp.Content.ReadFromJsonAsync<OfferTraceLinkDto>())!;
        Assert.Equal(claimId, finalDto.ClaimId);
        Assert.Equal(collectionId, finalDto.CollectionId);
        Assert.Equal(3, finalDto.Events.Count);
        Assert.Equal(
            [SafetyTraceEventType.OfferTraceRegistered, SafetyTraceEventType.ClaimLinked, SafetyTraceEventType.CollectionLinked],
            finalDto.Events.Select(e => e.EventType).ToArray());
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Trace Tester",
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
