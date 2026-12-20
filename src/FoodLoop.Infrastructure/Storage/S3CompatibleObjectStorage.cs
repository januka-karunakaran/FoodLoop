using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Infrastructure.Storage;

/// <summary>
/// S3-compatible private object storage adapter using AWS Signature Version 4 over HTTP.
/// Enforces private ACLs and short-lived presigned read URLs.
/// </summary>
public sealed class S3CompatibleObjectStorage(
    HttpClient httpClient,
    IOptions<PrivateObjectStorageOptions> options,
    TimeProvider? timeProvider = null) : IPrivateObjectStorage
{
    private readonly HttpClient _httpClient = httpClient;
    private readonly PrivateObjectStorageOptions _options = options.Value;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<StoredObjectDescriptor> PutPrivateObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        EnsureConfiguredAndPrivate();
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("Content type is required.", nameof(contentType));
        }

        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        using var buffer = new MemoryStream();
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var now = _timeProvider.GetUtcNow();

        var endpoint = BuildObjectUri(normalizedKey);
        using var request = new HttpRequestMessage(HttpMethod.Put, endpoint)
        {
            Content = new ByteArrayContent(bytes)
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType.Trim());
        request.Headers.Add("x-amz-acl", "private");

        SignRequest(request, endpoint, sha256Hex, now);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return new StoredObjectDescriptor(
            normalizedKey,
            _options.BucketName,
            contentType.Trim(),
            bytes.LongLength,
            sha256Hex,
            now);
    }

    public async Task<StoredObjectContent?> GetPrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsureConfiguredAndPrivate();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var endpoint = BuildObjectUri(normalizedKey);
        var now = _timeProvider.GetUtcNow();

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        SignRequest(request, endpoint, EmptyPayloadSha256, now);

        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return null;
        }

        response.EnsureSuccessStatusCode();

        var ms = new MemoryStream();
        await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken))
        {
            await remoteStream.CopyToAsync(ms, cancellationToken);
        }

        var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));
        ms.Position = 0;
        response.Dispose();

        return new StoredObjectContent(ms, contentType, ms.Length, sha256Hex);
    }

    public async Task<bool> DeletePrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsureConfiguredAndPrivate();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var endpoint = BuildObjectUri(normalizedKey);
        var now = _timeProvider.GetUtcNow();

        using var request = new HttpRequestMessage(HttpMethod.Delete, endpoint);
        SignRequest(request, endpoint, EmptyPayloadSha256, now);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task<bool> ExistsAsync(
        string objectKey,
        CancellationToken cancellationToken = default)
    {
        EnsureConfiguredAndPrivate();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var endpoint = BuildObjectUri(normalizedKey);
        var now = _timeProvider.GetUtcNow();

        using var request = new HttpRequestMessage(HttpMethod.Head, endpoint);
        SignRequest(request, endpoint, EmptyPayloadSha256, now);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public Task<Uri> CreatePresignedReadUrlAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
    {
        EnsureConfiguredAndPrivate();
        var normalizedKey = PrivateObjectKeyValidator.NormalizeAndValidate(objectKey);
        var expiresSeconds = PrivateObjectKeyValidator.ValidatePresignedLifetimeSeconds(lifetime, _options.MaxPresignedUrlLifetimeSeconds);
        var now = _timeProvider.GetUtcNow();
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        var endpoint = BuildObjectUri(normalizedKey);
        var hostHeader = endpoint.IsDefaultPort ? endpoint.Host : $"{endpoint.Host}:{endpoint.Port}";
        var credentialScope = $"{dateStamp}/{_options.Region}/s3/aws4_request";
        var credential = $"{_options.AccessKeyId}/{credentialScope}";

        var queryParams = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-Amz-Algorithm"] = "AWS4-HMAC-SHA256",
            ["X-Amz-Credential"] = credential,
            ["X-Amz-Date"] = amzDate,
            ["X-Amz-Expires"] = expiresSeconds.ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host"
        };

        var canonicalQuery = string.Join("&", queryParams.Select(kvp =>
            $"{AwsUrlEncode(kvp.Key)}={AwsUrlEncode(kvp.Value)}"));

        var canonicalHeaders = $"host:{hostHeader}\n";
        var canonicalRequest = $"GET\n{endpoint.AbsolutePath}\n{canonicalQuery}\n{canonicalHeaders}\nhost\nUNSIGNED-PAYLOAD";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{Sha256Hex(canonicalRequest)}";
        var signature = ComputeSigV4Signature(dateStamp, stringToSign);

        var presigned = new Uri($"{endpoint.GetLeftPart(UriPartial.Path)}?{canonicalQuery}&X-Amz-Signature={signature}");
        return Task.FromResult(presigned);
    }

    private const string EmptyPayloadSha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private void EnsureConfiguredAndPrivate()
    {
        if (!_options.BlockPublicAcl)
        {
            throw new InvalidOperationException("Public ACLs are prohibited for S3 private object storage.");
        }

        if (string.IsNullOrWhiteSpace(_options.BucketName))
        {
            throw new InvalidOperationException("S3 BucketName must be configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.ServiceUrl))
        {
            throw new InvalidOperationException("S3 ServiceUrl must be configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.AccessKeyId) || string.IsNullOrWhiteSpace(_options.SecretAccessKey))
        {
            throw new InvalidOperationException("S3 AccessKeyId and SecretAccessKey must be configured.");
        }
    }

    private Uri BuildObjectUri(string normalizedKey)
    {
        var baseUri = new Uri(_options.ServiceUrl!.TrimEnd('/'), UriKind.Absolute);
        var encodedKey = string.Join("/", normalizedKey.Split('/').Select(AwsUrlEncode));

        if (_options.ForcePathStyle)
        {
            return new Uri(baseUri, $"/{Uri.EscapeDataString(_options.BucketName)}/{encodedKey}");
        }

        var builder = new UriBuilder(baseUri)
        {
            Host = $"{_options.BucketName}.{baseUri.Host}",
            Path = $"/{encodedKey}"
        };
        return builder.Uri;
    }

    private void SignRequest(HttpRequestMessage request, Uri endpoint, string payloadSha256, DateTimeOffset now)
    {
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var hostHeader = endpoint.IsDefaultPort ? endpoint.Host : $"{endpoint.Host}:{endpoint.Port}";

        request.Headers.Host = hostHeader;
        request.Headers.Add("x-amz-date", amzDate);
        request.Headers.Add("x-amz-content-sha256", payloadSha256);

        var headersToSign = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = hostHeader,
            ["x-amz-content-sha256"] = payloadSha256,
            ["x-amz-date"] = amzDate
        };

        if (request.Headers.TryGetValues("x-amz-acl", out var aclValues))
        {
            headersToSign["x-amz-acl"] = string.Join(",", aclValues);
        }

        var canonicalHeaders = string.Concat(headersToSign.Select(kvp => $"{kvp.Key}:{kvp.Value.Trim()}\n"));
        var signedHeaders = string.Join(";", headersToSign.Keys);
        var canonicalRequest = $"{request.Method.Method}\n{endpoint.AbsolutePath}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadSha256}";

        var credentialScope = $"{dateStamp}/{_options.Region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{Sha256Hex(canonicalRequest)}";
        var signature = ComputeSigV4Signature(dateStamp, stringToSign);

        request.Headers.TryAddWithoutValidation(
            "Authorization",
            $"AWS4-HMAC-SHA256 Credential={_options.AccessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private string ComputeSigV4Signature(string dateStamp, string stringToSign)
    {
        var kSecret = Encoding.UTF8.GetBytes("AWS4" + _options.SecretAccessKey);
        var kDate = HmacSha256(kSecret, dateStamp);
        var kRegion = HmacSha256(kDate, _options.Region);
        var kService = HmacSha256(kRegion, "s3");
        var kSigning = HmacSha256(kService, "aws4_request");
        return Convert.ToHexStringLower(HmacSha256(kSigning, stringToSign));
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Sha256Hex(string data)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)));

    private static string AwsUrlEncode(string value)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            if ((b >= 'a' && b <= 'z') || (b >= 'A' && b <= 'Z') || (b >= '0' && b <= '9')
                || b == '-' || b == '_' || b == '.' || b == '~')
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }
}
