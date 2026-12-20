namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Metadata describing a privately stored binary object.
/// </summary>
public sealed record StoredObjectDescriptor(
    string ObjectKey,
    string Bucket,
    string ContentType,
    long SizeBytes,
    string Sha256Hex,
    DateTimeOffset StoredAtUtc);

/// <summary>
/// Streamed binary content and metadata for a privately stored object.
/// </summary>
public sealed class StoredObjectContent(
    Stream content,
    string contentType,
    long sizeBytes,
    string sha256Hex) : IDisposable, IAsyncDisposable
{
    public Stream Content { get; } = content;
    public string ContentType { get; } = contentType;
    public long SizeBytes { get; } = sizeBytes;
    public string Sha256Hex { get; } = sha256Hex;

    public void Dispose() => Content.Dispose();

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>
/// Private object storage abstraction supporting S3-compatible buckets and local development substitutes.
/// Objects must never be exposed via public-read ACLs or unauthenticated web roots.
/// </summary>
public interface IPrivateObjectStorage
{
    Task<StoredObjectDescriptor> PutPrivateObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default);

    Task<StoredObjectContent?> GetPrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default);

    Task<bool> DeletePrivateObjectAsync(
        string objectKey,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        string objectKey,
        CancellationToken cancellationToken = default);

    Task<Uri> CreatePresignedReadUrlAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default);
}
