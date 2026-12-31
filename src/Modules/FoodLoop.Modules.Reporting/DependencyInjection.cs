using FoodLoop.Modules.Reporting.Application;
using FoodLoop.Modules.Reporting.Options;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.Modules.Reporting;

/// <summary>
/// Dependency injection registration for the Reporting module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services)
    {
        services.AddOptions<ImpactEstimateOptions>();
        services.AddSingleton<IImpactEstimateCalculator, ImpactEstimateCalculator>();
        services.AddScoped<IReportingService, ReportingService>();
        return services;
    }
}
