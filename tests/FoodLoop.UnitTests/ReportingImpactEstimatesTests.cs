using FoodLoop.Modules.Reporting.Application;
using FoodLoop.Modules.Reporting.Options;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingImpactEstimatesTests
{
    [Fact]
    public void Calculate_DoesNotInventDefaults_WhenMethodologyUnconfigured()
    {
        var calculator = new ImpactEstimateCalculator(
            Microsoft.Extensions.Options.Options.Create(new ImpactEstimateOptions()));

        var quantities = new[]
        {
            new UnitQuantityMetricsDto("Kilogram", 25m, 5m, 5m, 15m, 0m, 0m)
        };

        var result = calculator.Calculate(Guid.NewGuid(), "Donor", null, null, quantities);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsMethodologyConfigured);
        Assert.Null(result.Value.MethodologyName);
        Assert.Contains("Estimated figures only", result.Value.EstimateDisclaimer, StringComparison.Ordinal);

        var item = Assert.Single(result.Value.EstimatesByUnit);
        Assert.False(item.IsEstimateAvailable);
        Assert.Null(item.EstimatedMeals);
        Assert.Null(item.EstimatedCo2Kg);
        Assert.Contains("EstimateUnavailable", item.EstimateLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void Calculate_AppliesConfiguredMethodology_WithExplicitEstimateLabels_AndLeavesUnconfiguredUnitsNull()
    {
        var options = new ImpactEstimateOptions
        {
            MethodologyName = "FoodRescueStandard",
            MethodologyVersion = "v2026.1",
            SourceReference = "https://example.org/methodology",
            UnitConversions = new Dictionary<string, UnitEstimateConversionOptions>(StringComparer.OrdinalIgnoreCase)
            {
                ["Kilogram"] = new() { MealsPerUnit = 2.5m, Co2KgPerUnit = 3.2m }
            }
        };

        var calculator = new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(options));
        var quantities = new[]
        {
            new UnitQuantityMetricsDto("Kilogram", 20m, 0m, 0m, 10m, 0m, 10m),
            new UnitQuantityMetricsDto("Crate", 5m, 0m, 0m, 4m, 1m, 0m)
        };

        var result = calculator.Calculate(null, "Platform", null, null, quantities);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.IsMethodologyConfigured);
        Assert.Equal("FoodRescueStandard", result.Value.MethodologyName);
        Assert.Equal("v2026.1", result.Value.MethodologyVersion);

        var kg = Assert.Single(result.Value.EstimatesByUnit, e => e.Unit == "Kilogram");
        Assert.True(kg.IsEstimateAvailable);
        Assert.Equal(25m, kg.EstimatedMeals);
        Assert.Equal(32m, kg.EstimatedCo2Kg);
        Assert.Contains("Estimated (not measured)", kg.EstimateLabel, StringComparison.Ordinal);
        Assert.Equal("https://example.org/methodology", kg.SourceReference);

        var crate = Assert.Single(result.Value.EstimatesByUnit, e => e.Unit == "Crate");
        Assert.False(crate.IsEstimateAvailable);
        Assert.Null(crate.EstimatedMeals);
        Assert.Null(crate.EstimatedCo2Kg);
        Assert.Contains("EstimateUnavailable", crate.EstimateLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void Calculate_RejectsNegativeConversionFactors()
    {
        var options = new ImpactEstimateOptions
        {
            MethodologyName = "BadConfig",
            UnitConversions = new Dictionary<string, UnitEstimateConversionOptions>(StringComparer.OrdinalIgnoreCase)
            {
                ["Kilogram"] = new() { MealsPerUnit = -1m, Co2KgPerUnit = 2m }
            }
        };

        var calculator = new ImpactEstimateCalculator(Microsoft.Extensions.Options.Options.Create(options));
        var result = calculator.Calculate(null, "Platform", null, null, []);

        Assert.True(result.IsFailure);
        Assert.Equal("Reporting.InvalidEstimateMethodology", result.Error.Code);
    }
}
