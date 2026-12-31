namespace FoodLoop.Modules.Reporting.Options;

/// <summary>
/// Configurable impact estimation methodology. Defaults remain unconfigured so conversion factors are never fabricated.
/// </summary>
public sealed class ImpactEstimateOptions
{
    public const string SectionName = "ImpactEstimation";

    public string? MethodologyName { get; set; }

    public string? MethodologyVersion { get; set; }

    public string? SourceReference { get; set; }

    public Dictionary<string, UnitEstimateConversionOptions> UnitConversions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Per-unit conversion factors for meal and CO2e estimation.
/// </summary>
public sealed class UnitEstimateConversionOptions
{
    public decimal? MealsPerUnit { get; set; }

    public decimal? Co2KgPerUnit { get; set; }

    public string? Notes { get; set; }
}
