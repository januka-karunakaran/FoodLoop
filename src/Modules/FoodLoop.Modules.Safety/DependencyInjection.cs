using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Safety;

/// <summary>
/// Dependency injection registration for the Safety module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddSafetyModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<SafetyDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(SafetyDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", SafetyDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.Replace(ServiceDescriptor.Singleton<IOfferSafetyPolicy, OfferSafetyPolicy>());
        services.AddScoped<ISafetyListingPolicyService, SafetyListingPolicyService>();
        services.AddScoped<ISafetyTraceService, SafetyTraceService>();
        services.Replace(ServiceDescriptor.Scoped<IOfferListingRestrictionPolicy, SafetyListingRestrictionPolicy>());

        return services;
    }
}
