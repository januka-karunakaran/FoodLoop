using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Api.Options;

/// <summary>
/// Configuration options for S3-compatible object storage.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    [Required(AllowEmptyStrings = false)]
    public string Provider { get; init; } = "S3";

    [Required(AllowEmptyStrings = false)]
    public string BucketName { get; init; } = string.Empty;

    public string? ServiceUrl { get; init; }
}
