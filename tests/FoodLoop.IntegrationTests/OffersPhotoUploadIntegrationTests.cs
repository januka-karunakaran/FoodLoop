using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OffersPhotoUploadIntegrationTests(PostgresContainerFixture fixture)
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

    private static readonly byte[] ValidJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    [Fact]
    public async Task PhotoUpload_EnforcesOwnership_ValidatesContentAndSize_AndPersistsMetadata()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-photo-int-{Guid.NewGuid():N}");

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Storage:Provider"] = "LocalDev",
                        ["Storage:BucketName"] = "foodloop-int-test",
                        ["Storage:LocalRootPath"] = tempStorageRoot
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(sender);
                });
            });

        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
            }

            using var ownerClient = factory.CreateClient();
            using var outsiderClient = factory.CreateClient();
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"photo-owner-{suffix}@foodloop.lk", PlatformRole.Donor);
            var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"photo-outsider-{suffix}@foodloop.lk", PlatformRole.Donor);

            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var org = (await (await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Photo Bakery {suffix}",
                OrganizationType.Donor,
                $"PH-{suffix}"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            var draftResp = await ownerClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id,
                "Freshly Baked Bread",
                "Surplus artisan loaves.",
                FoodCategory.BakeryAndPastry,
                MeasurementUnit.Loaf,
                10m));
            draftResp.EnsureSuccessStatusCode();
            var offer = (await draftResp.Content.ReadFromJsonAsync<FoodOfferResponse>())!;

            // 1. Valid JPEG upload by owner -> 201 Created
            using var validForm = CreateFileForm("bread.jpg", "image/jpeg", ValidJpeg);
            var uploadResp = await ownerClient.PostAsync($"/api/v1/offers/{offer.Id}/photos", validForm);
            Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
            var uploadedMeta = await uploadResp.Content.ReadFromJsonAsync<OfferPhotoMetadataResponse>();
            Assert.NotNull(uploadedMeta);
            Assert.Equal("image/jpeg", uploadedMeta!.ContentType);
            Assert.Equal(ValidJpeg.Length, uploadedMeta.SizeBytes);

            // 2. Spoofed HTML content -> 400 Bad Request
            using var spoofForm = CreateFileForm("evil.jpg", "image/jpeg", Encoding.UTF8.GetBytes("<html>bad</html>"));
            var spoofResp = await ownerClient.PostAsync($"/api/v1/offers/{offer.Id}/photos", spoofForm);
            Assert.Equal(HttpStatusCode.BadRequest, spoofResp.StatusCode);

            // 3. Oversized (>5 MiB) -> 400 Bad Request
            using var hugeForm = CreateFileForm("huge.jpg", "image/jpeg", new byte[(5 * 1024 * 1024) + 128]);
            var hugeResp = await ownerClient.PostAsync($"/api/v1/offers/{offer.Id}/photos", hugeForm);
            Assert.Equal(HttpStatusCode.BadRequest, hugeResp.StatusCode);

            // 4. Outsider upload -> 403 Forbidden
            outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);
            using var outsiderForm = CreateFileForm("steal.jpg", "image/jpeg", ValidJpeg);
            var outsiderResp = await outsiderClient.PostAsync($"/api/v1/offers/{offer.Id}/photos", outsiderForm);
            Assert.Equal(HttpStatusCode.Forbidden, outsiderResp.StatusCode);

            // 5. List metadata returns the 1 valid photo
            var listResp = await ownerClient.GetAsync($"/api/v1/offers/{offer.Id}/photos");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = await listResp.Content.ReadFromJsonAsync<List<OfferPhotoMetadataResponse>>();
            Assert.NotNull(list);
            var single = Assert.Single(list!);
            Assert.Equal(uploadedMeta.Id, single.Id);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
    }

    private static MultipartFormDataContent CreateFileForm(string fileName, string contentType, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        return form;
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
            fullName = "Photo Tester",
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
