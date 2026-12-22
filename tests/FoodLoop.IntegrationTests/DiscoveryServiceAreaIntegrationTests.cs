using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Domain;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DiscoveryServiceAreaIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task ServiceAreaEndpoints_PersistRadiusAndPolygon_AndRejectInvalidGeometries()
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
            await scope.ServiceProvider.GetRequiredService<DiscoveryDbContext>().Database.MigrateAsync();
        }

        using var client = factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var token = await RegisterVerifyAndLoginAsync(client, sender, $"area-user-{suffix}@foodloop.lk");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var orgId = Guid.NewGuid();

        // 1. Upsert Radius -> 200 OK
        var radiusResp = await client.PutAsJsonAsync(
            $"/api/v1/discovery/service-areas/{orgId}",
            new UpsertRecipientServiceAreaRequest(ServiceAreaMode.Radius, 6.9271, 79.8612, 8000, null));
        Assert.Equal(HttpStatusCode.OK, radiusResp.StatusCode);
        var radiusDto = (await radiusResp.Content.ReadFromJsonAsync<RecipientServiceAreaResponse>())!;
        Assert.Equal(ServiceAreaMode.Radius, radiusDto.Mode);
        Assert.Equal(8000, radiusDto.RadiusMeters);

        // 2. Reject invalid bowtie polygon -> 400 Bad Request
        var badPolyResp = await client.PutAsJsonAsync(
            $"/api/v1/discovery/service-areas/{orgId}",
            new UpsertRecipientServiceAreaRequest(
                ServiceAreaMode.Polygon,
                null,
                null,
                null,
                [
                    new GeoCoordinate(6.90, 79.85),
                    new GeoCoordinate(6.95, 79.90),
                    new GeoCoordinate(6.95, 79.85),
                    new GeoCoordinate(6.90, 79.90)
                ]));
        Assert.Equal(HttpStatusCode.BadRequest, badPolyResp.StatusCode);

        // 3. Upsert valid Polygon -> 200 OK, and GET returns it
        var validPolyResp = await client.PutAsJsonAsync(
            $"/api/v1/discovery/service-areas/{orgId}",
            new UpsertRecipientServiceAreaRequest(
                ServiceAreaMode.Polygon,
                null,
                null,
                null,
                [
                    new GeoCoordinate(6.90, 79.85),
                    new GeoCoordinate(6.95, 79.85),
                    new GeoCoordinate(6.95, 79.90),
                    new GeoCoordinate(6.90, 79.90)
                ]));
        Assert.Equal(HttpStatusCode.OK, validPolyResp.StatusCode);

        var getResp = await client.GetAsync($"/api/v1/discovery/service-areas/{orgId}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var polyDto = (await getResp.Content.ReadFromJsonAsync<RecipientServiceAreaResponse>())!;
        Assert.Equal(ServiceAreaMode.Polygon, polyDto.Mode);
        Assert.Null(polyDto.RadiusMeters);
        Assert.NotNull(polyDto.PolygonVertices);
        Assert.True(polyDto.PolygonVertices!.Count >= 4);
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Area Tester",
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
