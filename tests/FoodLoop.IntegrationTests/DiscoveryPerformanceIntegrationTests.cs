using System.Collections.Concurrent;
using System.Diagnostics;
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
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DiscoveryPerformanceIntegrationTests(
    PostgresContainerFixture fixture,
    ITestOutputHelper output)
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
    public async Task DiscoveryEndpoint_UsesSpatialIndex_AndMeetsPilotP95Latency()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-disc-perf-{Guid.NewGuid():N}");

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

            using var adminClient = factory.CreateClient();
            var adminEmail = $"perf-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            using var recipientClient = factory.CreateClient();
            var recipientToken = await RegisterVerifyAndLoginAsync(recipientClient, sender, $"perf-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recipientClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recipientToken);
            var recOrg = await CreateAndVerifyOrgAsync(recipientClient, adminClient, $"Perf Recipient {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var donorOrgId = Guid.NewGuid();
            var seededOffers = new List<FoodOffer>(250);
            for (var i = 0; i < 250; i++)
            {
                var lat = 6.85 + ((i % 25) * 0.01);
                var lon = 79.84 + ((i / 25) * 0.01);
                var offer = FoodOffer.CreateDraft(donorOrgId, Guid.NewGuid(), $"Pilot Offer {i}", "Pilot load", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
                offer.SetPickupWindowAndLocation(now.AddMinutes(10), now.AddHours(4), now.AddHours(5), "10 St", "Colombo", "Colombo", lat, lon, now);
                offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
                offer.Publish(now);
                seededOffers.Add(offer);
            }

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.AddRange(seededOffers);
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync("ANALYZE offers.food_offers;");

                await using var tx = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off;");
                var planLines = await db.Database
                    .SqlQueryRaw<string>(
                        """
                        EXPLAIN (ANALYZE)
                        SELECT "Id"
                        FROM offers.food_offers
                        WHERE "PickupLocation" IS NOT NULL
                          AND ST_DWithin("PickupLocation", ST_SetSRID(ST_MakePoint(79.8612, 6.9271), 4326)::geography, 10000)
                        """)
                    .ToListAsync();
                await tx.RollbackAsync();

                var planText = string.Join("\n", planLines);
                output.WriteLine("EXPLAIN ANALYZE plan:\n" + planText);
                Assert.Contains("ix_food_offers_pickup_location_gist", planText, StringComparison.Ordinal);
            }

            try
            {
                var url = $"/api/v1/discovery/offers?recipientOrganizationId={recOrg.Id}&latitude=6.9271&longitude=79.8612&radiusMeters=10000&sortBy=BestMatch&page=1&pageSize=20";

                // Warm-up request
                var warmup = await recipientClient.GetAsync(url);
                Assert.Equal(HttpStatusCode.OK, warmup.StatusCode);

                var latenciesMs = new List<double>(30);
                for (var i = 0; i < 30; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var resp = await recipientClient.GetAsync(url);
                    sw.Stop();
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
                }

                latenciesMs.Sort();
                var p95Index = (int)Math.Ceiling(latenciesMs.Count * 0.95) - 1;
                var p95Ms = latenciesMs[Math.Clamp(p95Index, 0, latenciesMs.Count - 1)];
                output.WriteLine($"Pilot Discovery 30-request p95 latency: {p95Ms:F2} ms (min={latenciesMs[0]:F2} ms, max={latenciesMs[^1]:F2} ms)");
                Assert.True(p95Ms < 1000.0, $"Expected p95 < 1000ms on CI runner, observed {p95Ms:F2}ms.");
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.RemoveRange(seededOffers);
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
            fullName = "Perf Tester",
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
