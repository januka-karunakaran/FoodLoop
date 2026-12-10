namespace FoodLoop.Infrastructure.Persistence;

/// <summary>
/// Baseline platform metadata entity used to anchor the initial PostgreSQL/PostGIS schema migration.
/// </summary>
public sealed class SystemBaselineMetadata
{
    public Guid Id { get; init; }

    public string Key { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; init; }
}
