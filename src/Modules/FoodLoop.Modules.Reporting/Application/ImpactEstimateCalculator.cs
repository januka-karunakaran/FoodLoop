using FoodLoop.Modules.Reporting.Options;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Reporting.Application;

/// <summary>
/// Computes explicitly labeled impact estimates solely from configured conversion methodology without inventing defaults.
/// </summary>
public interface IImpactEstimateCalculator
{
    Result<ImpactEstimatesResponse> Calculate(
        Guid? organizationId,
        string scope,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        IReadOnlyList<UnitQuantityMetricsDto> quantitiesByUnit);
}

public sealed class ImpactEstimateCalculator(IOptions<ImpactEstimateOptions> optionsAccessor) : IImpactEstimateCalculator
{
    public const string StandardDisclaimer =
        "Estimated figures only (not directly measured). Estimates are computed exclusively when an explicit conversion methodology is configured for each unit.";

    public Result<ImpactEstimatesResponse> Calculate(
        Guid? organizationId,
        string scope,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        IReadOnlyList<UnitQuantityMetricsDto> quantitiesByUnit)
    {
        var options = optionsAccessor.Value;
        var hasMethodologyName = !string.IsNullOrWhiteSpace(options.MethodologyName);
        var conversions = options.UnitConversions ?? new Dictionary<string, UnitEstimateConversionOptions>(StringComparer.OrdinalIgnoreCase);

        foreach (var (unit, factor) in conversions)
        {
            if (factor.MealsPerUnit is < 0m || factor.Co2KgPerUnit is < 0m)
            {
                return Result.Failure<ImpactEstimatesResponse>(
                    new Error("Reporting.InvalidEstimateMethodology", $"Configured conversion factors for unit '{unit}' must be non-negative."));
            }
        }

        var items = new List<ImpactEstimateItemDto>(quantitiesByUnit.Count);
        var anyUnitConfigured = false;

        foreach (var qty in quantitiesByUnit)
        {
            if (hasMethodologyName &&
                conversions.TryGetValue(qty.Unit, out var factor) &&
                (factor.MealsPerUnit.HasValue || factor.Co2KgPerUnit.HasValue))
            {
                anyUnitConfigured = true;
                var meals = factor.MealsPerUnit.HasValue ? decimal.Round(qty.CollectedQuantity * factor.MealsPerUnit.Value, 3) : (decimal?)null;
                var co2 = factor.Co2KgPerUnit.HasValue ? decimal.Round(qty.CollectedQuantity * factor.Co2KgPerUnit.Value, 3) : (decimal?)null;
                var label = string.IsNullOrWhiteSpace(options.MethodologyVersion)
                    ? $"Estimated (not measured) using '{options.MethodologyName}'"
                    : $"Estimated (not measured) using '{options.MethodologyName}' ({options.MethodologyVersion})";

                items.Add(new ImpactEstimateItemDto(
                    qty.Unit,
                    qty.CollectedQuantity,
                    true,
                    meals,
                    co2,
                    label,
                    options.MethodologyName,
                    options.MethodologyVersion,
                    options.SourceReference));
            }
            else
            {
                items.Add(new ImpactEstimateItemDto(
                    qty.Unit,
                    qty.CollectedQuantity,
                    false,
                    null,
                    null,
                    $"EstimateUnavailable — no conversion methodology configured for unit '{qty.Unit}'",
                    hasMethodologyName ? options.MethodologyName : null,
                    hasMethodologyName ? options.MethodologyVersion : null,
                    hasMethodologyName ? options.SourceReference : null));
            }
        }

        var isMethodologyConfigured = hasMethodologyName && conversions.Count > 0 && (quantitiesByUnit.Count == 0 || anyUnitConfigured);

        return Result.Success(new ImpactEstimatesResponse(
            organizationId,
            scope,
            fromUtc,
            toUtc,
            isMethodologyConfigured,
            hasMethodologyName ? options.MethodologyName : null,
            hasMethodologyName ? options.MethodologyVersion : null,
            StandardDisclaimer,
            items));
    }
}
