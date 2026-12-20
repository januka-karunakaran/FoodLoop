using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Infrastructure.Storage;

/// <summary>
/// Local filesystem substitute for private S3 object storage in development and automated tests.
/// Stores objects outside any public web root and issues short-lived HMAC-signed read URLs.
/// </summary>
public sealed class LocalPrivateObjectStorage(
    IOptions<PrivateObjectStorageOptions> options,
    TimeProvider? timeProvider = null) : IPrivateObjectStorage
{
    private sealed record ObjectMetadata(
        string ContentType,
        long SizeBytes,
        string Sha256Hex,
        DateTimeOffset StoredAtUtc);

    private readonly PrivateObjectStorageOptions _options = options.Value;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<StoredObjectDescriptor> PutPrivateObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        EnsurePrivatePolicy();
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("Content type is required.", nameof(contentType));
        }

        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var rootPath = GetValidatedRootPath();
        var dataPath = ResolveSafePath(rootPath, normalizedKey);
        var metaPath = dataPath + ".meta.json";

        Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        long sizeBytes = 0;
        using var sha256 = SHA256.Create();
        await using (var fileStream = new FileStream(dataPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        await using (var cryptoStream = new CryptoStream(fileStream, sha256, CryptoStreamMode.Write))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await cryptoStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                sizeBytes += read;
            }

            await cryptoStream.FlushFinalBlockAsync(cancellationToken);
        }

        var sha256Hex = Convert.ToHexStringLower(sha256.Hash!);
        var storedAt = _timeProvider.GetUtcNow();
        var metadata = new ObjectMetadata(contentType.Trim(), sizeBytes, sha256Hex, storedAt);
        var metadataJson = JsonSerializer.Serialize(metadata);
        await File.WriteAllTextAsync(metaPath, metadataJson, cancellationToken);

        return new StoredObjectDescriptor(
            normalizedKey,
            _options.BucketName,
            metadata.ContentType,
            sizeBytes,
            sha256Hex,
            storedAt);
    }

    public async Task<StoredObjectContent?> GetPrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsurePrivatePolicy();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var rootPath = GetValidatedRootPath();
        var dataPath = ResolveSafePath(rootPath, normalizedKey);
        var metaPath = dataPath + ".meta.json";

        if (!File.Exists(dataPath) || !File.Exists(metaPath))
        {
            return null;
        }

        var metadataJson = await File.ReadAllTextAsync(metaPath, cancellationToken);
        var metadata = JsonSerializer.Deserialize<ObjectMetadata>(metadataJson)
            ?? throw new InvalidOperationException("Corrupt object metadata.");

        Stream stream = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return new StoredObjectContent(stream, metadata.ContentType, metadata.SizeBytes, metadata.Sha256Hex);
    }

    public Task<bool> DeletePrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsurePrivatePolicy();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var rootPath = GetValidatedRootPath();
        var dataPath = ResolveSafePath(rootPath, normalizedKey);
        var metaPath = dataPath + ".meta.json";

        var deleted = false;
        if (File.Exists(dataPath))
        {
            File.Delete(dataPath);
            deleted = true;
        }

        if (File.Exists(metaPath))
        {
            File.Delete(metaPath);
        }

        return Task.FromResult(deleted);
    }

    public Task<bool> ExistsAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsurePrivatePolicy();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var rootPath = GetValidatedRootPath();
        var dataPath = ResolveSafePath(rootPath, normalizedKey);
        return Task.FromResult(File.Exists(dataPath));
    }

    public Task<Uri> CreatePresignedReadUrlAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
    {
        EnsurePrivatePolicy();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var seconds = PrivateObjectKeyValidator.ValidatePresignedLifetimeSeconds(lifetime, _options.MaxPresignedUrlLifetimeSeconds);
        var expiresAt = _timeProvider.GetUtcNow().AddSeconds(seconds).ToUnixTimeSeconds();

        var signature = ComputeSignature(normalizedKey, expiresAt);
        var uri = new Uri(
            $"https://local-storage.foodloop.internal/objects?bucket={Uri.EscapeDataString(_options.BucketName)}&key={Uri.EscapeDataString(normalizedKey)}&expires={expiresAt}&sig={signature}",
            UriKind.Absolute);

        return Task.FromResult(uri);
    }

    public bool ValidatePresignedReadUrl(Uri uri, string expectedKey)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var normalizedExpected = PrivateObjectKeyValidator.NormalizeAndValidate(expectedKey);

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("key", out var key)
            || !query.TryGetValue("expires", out var expiresRaw)
            || !query.TryGetValue("sig", out var sig))
        {
            return false;
        }

        if (!string.Equals(key, normalizedExpected, StringComparison.Ordinal))
        {
            return false;
        }

        if (!long.TryParse(expiresRaw, out var expiresUnix))
        {
            return false;
        }

        if (_timeProvider.GetUtcNow().ToUnixTimeSeconds() > expiresUnix)
        {
            return false;
        }

        var expectedSig = ComputeSignature(key, expiresUnix);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(sig),
            Encoding.UTF8.GetBytes(expectedSig));
    }

    private void EnsurePrivatePolicy()
    {
        if (!_options.BlockPublicAcl)
        {
            throw new InvalidOperationException("Public ACLs are prohibited for private object storage.");
        }
    }

    private string GetValidatedRootPath()
    {
        var fullRoot = Path.GetFullPath(_options.LocalRootPath);
        if (fullRoot.Contains($"{Path.DirectorySeparatorChar}wwwroot", StringComparison.OrdinalIgnoreCase)
            || fullRoot.EndsWith("wwwroot", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Private object storage root must not reside inside a public wwwroot directory.");
        }

        return fullRoot;
    }

    private static string ResolveSafePath(string rootPath, string normalizedKey)
    {
        var platformRelative = normalizedKey.Replace('/', Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(rootPath, platformRelative));
        var normalizedRoot = rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(normalizedRoot, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved object path escapes the private storage root.");
        }

        return combined;
    }

    private string ComputeSignature(string key, long expiresUnix)
    {
        if (string.IsNullOrWhiteSpace(_options.LocalSigningKey) || _options.LocalSigningKey.Length < 16)
        {
            throw new InvalidOperationException("LocalSigningKey must be at least 16 characters.");
        }

        var payload = $"{_options.BucketName}:{key}:{expiresUnix}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.LocalSigningKey));
        return Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(query))
        {
            return result;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0)
            {
                continue;
            }

            var name = Uri.UnescapeDataString(pair[..idx]);
            var val = Uri.UnescapeDataString(pair[(idx + 1)..]);
            result[name] = val;
        }

        return result;
    }
}
