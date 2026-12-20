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
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersPublishIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task PublishOffer_ShouldRequireVerifiedDonorAndSafetyPolicy_AndBlockWhenUnwiredOrSuspended()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-pub-{Guid.NewGuid():N}");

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
            }

            // Admin setup
            using var adminClient = factory.CreateClient();
            var adminEmail = $"pub-admin-{Guid.NewGuid():N}@foodloop.lk";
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

            // Donor org setup (initially Draft -> unverified)
            using var donorClient = factory.CreateClient();
            var donorToken = await RegisterVerifyAndLoginAsync(donorClient, sender, $"pub-donor-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            donorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);

            var org = (await (await donorClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Publish Donor {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "PUB-1"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            var offer = (await (await donorClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id,
                "Prepared Lunch Packs",
                "Rice and curry",
                FoodCategory.PreparedMeals,
                MeasurementUnit.Portion,
                30m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

            var now = DateTimeOffset.UtcNow;
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/pickup",
                new UpdateOfferPickupRequest(now.AddHours(1), now.AddHours(3), now.AddHours(4), "10 Rd", "Colombo", "Colombo", 6.9271, 79.8612))).StatusCode);

            // Ambient violates cold chain for PreparedMeals
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/safety",
                new UpdateOfferSafetyDetailsRequest(StorageCondition.Ambient, "Contains spices", null, now.AddMinutes(-20), now.AddHours(6), true))).StatusCode);

            // 1. Unverified donor cannot publish -> 403 Forbidden
            Assert.Equal(HttpStatusCode.Forbidden, (await donorClient.PostAsync($"/api/v1/offers/{offer.Id}/publish", null)).StatusCode);

            // Verify donor org via full org verification flow
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/profile",
                new UpdateOrganizationProfileRequest("10 Rd", "Colombo", "Colombo", "00100", "+94 11 111 2222", "pub@donor.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

            var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(pdfBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", "cert.pdf");
            Assert.Equal(HttpStatusCode.Created, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("OK"))).StatusCode);

            // 2. Cold-chain policy violation (PreparedMeals + Ambient) blocks publish -> 400 BadRequest
            Assert.Equal(HttpStatusCode.BadRequest, (await donorClient.PostAsync($"/api/v1/offers/{offer.Id}/publish", null)).StatusCode);

            // 3. Fix safety storage condition to HotHeld and publish -> 200 OK
            Assert.Equal(HttpStatusCode.OK, (await donorClient.PutAsJsonAsync(
                $"/api/v1/offers/{offer.Id}/safety",
                new UpdateOfferSafetyDetailsRequest(StorageCondition.HotHeld, "Contains spices", "Keep hot", now.AddMinutes(-20), now.AddHours(6), true))).StatusCode);

            var pubResp = await donorClient.PostAsync($"/api/v1/offers/{offer.Id}/publish", null);
            Assert.Equal(HttpStatusCode.OK, pubResp.StatusCode);
            var published = (await pubResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;
            Assert.Equal(FoodOfferStatus.Published, published.Status);
            Assert.NotNull(published.PublishedAtUtc);

            // 4. BlockingDefaultOfferSafetyPolicy blocks publish if safety policy is unwired -> 409 Conflict
            await using var unwiredFactory = factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IOfferSafetyPolicy, BlockingDefaultOfferSafetyPolicy>());
                });
            });
            using var unwiredClient = unwiredFactory.CreateClient();
            unwiredClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", donorToken);
            var draft2 = (await (await unwiredClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id, "Second Batch", "Desc", FoodCategory.DryAndPackaged, MeasurementUnit.Pack, 5m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;
            Assert.Equal(HttpStatusCode.Conflict, (await unwiredClient.PostAsync($"/api/v1/offers/{draft2.Id}/publish", null)).StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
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
