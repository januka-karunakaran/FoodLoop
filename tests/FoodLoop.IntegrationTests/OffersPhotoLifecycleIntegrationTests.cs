using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Infrastructure.Storage;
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
public sealed class OffersPhotoLifecycleIntegrationTests(PostgresContainerFixture fixture)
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

    private sealed class FaultInjectingStorage(IPrivateObjectStorage inner) : IPrivateObjectStorage
    {
        public bool FailReads { get; set; }
        public bool FailDeletes { get; set; }

        public Task<StoredObjectDescriptor> PutPrivateObjectAsync(string objectKey, Stream content, string contentType, CancellationToken cancellationToken = default)
            => inner.PutPrivateObjectAsync(objectKey, content, contentType, cancellationToken);

        public Task<StoredObjectContent?> GetPrivateObjectAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            if (FailReads)
            {
                throw new IOException("Simulated object storage read failure.");
            }

            return inner.GetPrivateObjectAsync(objectKey, cancellationToken);
        }

        public Task<bool> DeletePrivateObjectAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            if (FailDeletes)
            {
                throw new IOException("Simulated object storage delete failure.");
            }

            return inner.DeletePrivateObjectAsync(objectKey, cancellationToken);
        }

        public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken = default)
            => inner.ExistsAsync(objectKey, cancellationToken);

        public Task<Uri> CreatePresignedReadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default)
            => inner.CreatePresignedReadUrlAsync(objectKey, lifetime, cancellationToken);
    }

    private static readonly byte[] ValidJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    [Fact]
    public async Task PhotoRetrievalAndCleanup_EnforcesAuth_ObjectKeyIsolation_AndHandlesStorageFailures()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-photo-life-{Guid.NewGuid():N}");
        FaultInjectingStorage? faultStorage = null;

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
                    services.RemoveAll<IPrivateObjectStorage>();
                    services.AddSingleton<IPrivateObjectStorage>(sp =>
                    {
                        var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PrivateObjectStorageOptions>>();
                        var inner = new LocalPrivateObjectStorage(opts, sp.GetService<TimeProvider>());
                        faultStorage = new FaultInjectingStorage(inner);
                        return faultStorage;
                    });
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

            using var anonClient = factory.CreateClient();
            using var ownerClient = factory.CreateClient();
            using var outsiderClient = factory.CreateClient();

            var suffix = Guid.NewGuid().ToString("N")[..8];
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"life-owner-{suffix}@foodloop.lk", PlatformRole.Donor);
            var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"life-outsider-{suffix}@foodloop.lk", PlatformRole.Donor);

            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

            var org = (await (await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Life Bakery {suffix}",
                OrganizationType.Donor,
                $"LF-{suffix}"))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            var offer = (await (await ownerClient.PostAsJsonAsync("/api/v1/offers", new CreateDraftOfferRequest(
                org.Id,
                "Draft Croissants",
                "Fresh batch",
                FoodCategory.BakeryAndPastry,
                MeasurementUnit.Loaf,
                6m))).Content.ReadFromJsonAsync<FoodOfferResponse>())!;

            // Upload valid photo
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(ValidJpeg);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(fileContent, "file", "croissant.jpg");

            var uploadResp = await ownerClient.PostAsync($"/api/v1/offers/{offer.Id}/photos", form);
            Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
            var meta = (await uploadResp.Content.ReadFromJsonAsync<OfferPhotoMetadataResponse>())!;

            // 1. Unauthenticated retrieval rejected -> 401
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);

            // 2. Outsider cannot retrieve draft offer photo -> 403
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);

            // 3. Owner retrieves draft offer photo -> 200 with private, no-store cache header
            var getResp = await ownerClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            Assert.Equal("image/jpeg", getResp.Content.Headers.ContentType?.MediaType);
            Assert.True(getResp.Headers.CacheControl?.Private);
            Assert.True(getResp.Headers.CacheControl?.NoStore);
            Assert.Equal(ValidJpeg, await getResp.Content.ReadAsByteArrayAsync());

            // 4. Simulated storage read failure -> 503
            faultStorage!.FailReads = true;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await ownerClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);
            faultStorage.FailReads = false;

            // 5. Object-key isolation: corrupted key pointing to another offer is blocked -> 403
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                var badPhoto = OfferPhoto.Create(
                    Guid.NewGuid(),
                    offer.Id,
                    org.Id,
                    Guid.NewGuid(),
                    $"offers/{Guid.NewGuid():N}/photos/escaped.jpg",
                    "escaped.jpg",
                    "image/jpeg",
                    12,
                    new string('b', 64),
                    DateTimeOffset.UtcNow);
                db.OfferPhotos.Add(badPhoto);
                await db.SaveChangesAsync();

                Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{badPhoto.Id}")).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.DeleteAsync($"/api/v1/offers/{offer.Id}/photos/{badPhoto.Id}")).StatusCode);
            }

            // 6. Outsider cannot delete -> 403
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.DeleteAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);

            // 7. Storage delete failure marks soft-deleted and returns 503, then CleanupDeletedPhotosAsync retries and removes row
            faultStorage.FailDeletes = true;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await ownerClient.DeleteAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync($"/api/v1/offers/{offer.Id}/photos/{meta.Id}")).StatusCode);

            faultStorage.FailDeletes = false;
            using (var scope = factory.Services.CreateScope())
            {
                var photoService = scope.ServiceProvider.GetRequiredService<IOfferPhotoService>();
                var cleaned = await photoService.CleanupDeletedPhotosAsync(CancellationToken.None);
                Assert.True(cleaned >= 1);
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

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Lifecycle Tester",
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
