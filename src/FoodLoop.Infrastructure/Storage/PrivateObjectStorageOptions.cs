namespace FoodLoop.Infrastructure.Storage;

/// <summary>
/// Configuration for private S3-compatible object storage and its local development substitute.
/// </summary>
public sealed class PrivateObjectStorageOptions
{
    public const string SectionName = "Storage";

    public string Provider { get; set; } = "LocalDev";

    public string BucketName { get; set; } = "foodloop-private";

    public string? ServiceUrl { get; set; }

    public string Region { get; set; } = "us-east-1";

    public string AccessKeyId { get; set; } = string.Empty;

    public string SecretAccessKey { get; set; } = string.Empty;

    public bool ForcePathStyle { get; set; } = true;

    public string LocalRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "foodloop-private-objects");

    public string LocalSigningKey { get; set; } = "dev-only-local-object-signing-key-32-chars";

    public int MaxPresignedUrlLifetimeSeconds { get; set; } = 300;

    /// <summary>
    /// Must remain true. Public ACLs are prohibited for private offer and safety objects.
    /// </summary>
    public bool BlockPublicAcl { get; set; } = true;
}
