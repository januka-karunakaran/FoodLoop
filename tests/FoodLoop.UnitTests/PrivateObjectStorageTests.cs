using System.Net;
using System.Text;
using FoodLoop.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class PrivateObjectStorageTests
{
    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        public DateTimeOffset CurrentUtc { get; set; } = initialUtc;
        public override DateTimeOffset GetUtcNow() => CurrentUtc;
    }

    private sealed class RecordingHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/leading/slash.jpg")]
    [InlineData("offers/../secret.jpg")]
    [InlineData("offers\\backslash.jpg")]
    [InlineData("offers//double.jpg")]
    [InlineData("public/offer-1.jpg")]
    [InlineData("wwwroot/offer-1.jpg")]
    [InlineData("offers/photo.jpg?acl=public-read")]
    public void KeyValidator_RejectsUnsafeOrPublicKeys(string unsafeKey)
    {
        Assert.ThrowsAny<Exception>(() => PrivateObjectKeyValidator.NormalizeAndValidate(unsafeKey));
    }

    [Fact]
    public void KeyValidator_EnforcesScopeAccessIsolation()
    {
        var offerId = Guid.NewGuid();
        var otherOfferId = Guid.NewGuid();
        var validKey = $"offers/{offerId:N}/photos/img1.jpg";
        var otherKey = $"offers/{otherOfferId:N}/photos/img1.jpg";

        PrivateObjectKeyValidator.EnsureScopeAccess(validKey, $"offers/{offerId:N}/photos");
        Assert.Throws<UnauthorizedAccessException>(() =>
            PrivateObjectKeyValidator.EnsureScopeAccess(otherKey, $"offers/{offerId:N}/photos"));
    }

    [Fact]
    public async Task LocalStorage_RoundTripAndSignedUrlAccessControl()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"foodloop-obj-test-{Guid.NewGuid():N}");
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        try
        {
            var storage = new LocalPrivateObjectStorage(
                Options.Create(new PrivateObjectStorageOptions
                {
                    Provider = "LocalDev",
                    BucketName = "foodloop-test",
                    LocalRootPath = tempRoot,
                    LocalSigningKey = "test-signing-key-minimum-32-characters",
                    MaxPresignedUrlLifetimeSeconds = 300,
                    BlockPublicAcl = true
                }),
                timeProvider);

            var payload = Encoding.UTF8.GetBytes("synthetic-jpeg-payload");
            await using var putStream = new MemoryStream(payload);
            var key = "offers/offer-123/photos/photo-1.jpg";

            var descriptor = await storage.PutPrivateObjectAsync(key, putStream, "image/jpeg");
            Assert.Equal(key, descriptor.ObjectKey);
            Assert.Equal(payload.Length, descriptor.SizeBytes);
            Assert.True(await storage.ExistsAsync(key));

            {
                await using var fetched = await storage.GetPrivateObjectAsync(key);
                Assert.NotNull(fetched);
                Assert.Equal("image/jpeg", fetched!.ContentType);
                Assert.Equal(descriptor.Sha256Hex, fetched.Sha256Hex);
            }

            var signedUrl = await storage.CreatePresignedReadUrlAsync(key, TimeSpan.FromSeconds(120));
            Assert.True(storage.ValidatePresignedReadUrl(signedUrl, key));
            Assert.False(storage.ValidatePresignedReadUrl(signedUrl, "offers/offer-999/photos/photo-1.jpg"));

            timeProvider.CurrentUtc = timeProvider.CurrentUtc.AddSeconds(121);
            Assert.False(storage.ValidatePresignedReadUrl(signedUrl, key));

            Assert.True(await storage.DeletePrivateObjectAsync(key));
            Assert.False(await storage.ExistsAsync(key));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LocalStorage_RejectsWwwrootAndPublicAcl()
    {
        var wwwrootStorage = new LocalPrivateObjectStorage(
            Options.Create(new PrivateObjectStorageOptions
            {
                LocalRootPath = Path.Combine(Path.GetTempPath(), "app", "wwwroot", "uploads"),
                BlockPublicAcl = true
            }));

        await using var ms = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            wwwrootStorage.PutPrivateObjectAsync("offers/1/photos/a.jpg", ms, "image/jpeg"));

        var publicAclStorage = new LocalPrivateObjectStorage(
            Options.Create(new PrivateObjectStorageOptions
            {
                LocalRootPath = Path.Combine(Path.GetTempPath(), $"foodloop-test-{Guid.NewGuid():N}"),
                BlockPublicAcl = false
            }));

        ms.Position = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            publicAclStorage.PutPrivateObjectAsync("offers/1/photos/a.jpg", ms, "image/jpeg"));
    }

    [Fact]
    public async Task S3Storage_EnforcesPrivateAclAndSigV4Headers()
    {
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
        var handler = new RecordingHttpMessageHandler(req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([10, 20, 30])
                    {
                        Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") }
                    }
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var s3 = new S3CompatibleObjectStorage(
            httpClient,
            Options.Create(new PrivateObjectStorageOptions
            {
                Provider = "S3",
                BucketName = "foodloop-private-bucket",
                ServiceUrl = "https://s3.example.test",
                Region = "us-east-1",
                AccessKeyId = "AKIAIOSFODNN7EXAMPLE",
                SecretAccessKey = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY",
                ForcePathStyle = true,
                MaxPresignedUrlLifetimeSeconds = 300,
                BlockPublicAcl = true
            }),
            timeProvider);

        await using var ms = new MemoryStream([10, 20, 30]);
        var key = "offers/o1/photos/p1.png";
        var descriptor = await s3.PutPrivateObjectAsync(key, ms, "image/png");
        Assert.Equal("foodloop-private-bucket", descriptor.Bucket);

        var putRequest = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, putRequest.Method);
        Assert.Equal("https://s3.example.test/foodloop-private-bucket/offers/o1/photos/p1.png", putRequest.RequestUri!.ToString());
        Assert.Equal("private", Assert.Single(putRequest.Headers.GetValues("x-amz-acl")));
        Assert.StartsWith("AWS4-HMAC-SHA256 ", Assert.Single(putRequest.Headers.GetValues("Authorization")));

        var presigned = await s3.CreatePresignedReadUrlAsync(key, TimeSpan.FromSeconds(180));
        Assert.Contains("X-Amz-Algorithm=AWS4-HMAC-SHA256", presigned.Query);
        Assert.Contains("X-Amz-Expires=180", presigned.Query);
        Assert.Contains("X-Amz-Signature=", presigned.Query);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            s3.CreatePresignedReadUrlAsync(key, TimeSpan.FromSeconds(600)));

        await using var fetched = await s3.GetPrivateObjectAsync(key);
        Assert.NotNull(fetched);
        Assert.Equal("image/png", fetched!.ContentType);
        Assert.Equal(3, fetched.SizeBytes);
    }
}
