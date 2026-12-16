using FoodLoop.Modules.Safety.Application;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.Modules.Safety;

/// <summary>
/// Dependency injection registration for the Safety module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddSafetyModule(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IOfferSafetyPolicy, OfferSafetyPolicy>());
        return services;
    }
}
