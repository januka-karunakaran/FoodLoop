using System.ComponentModel.DataAnnotations;

namespace FoodLoop.Api.Options;

/// <summary>
/// Configuration options for the primary PostgreSQL/PostGIS database connection.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    [Required(AllowEmptyStrings = false)]
    public string ConnectionString { get; init; } = string.Empty;

    [Range(1, 500)]
    public int MaxPoolSize { get; init; } = 50;

    [Range(1, 300)]
    public int CommandTimeoutSeconds { get; init; } = 30;
}
