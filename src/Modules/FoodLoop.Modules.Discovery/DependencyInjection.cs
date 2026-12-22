using FoodLoop.Modules.Discovery.Application;
using FoodLoop.Modules.Discovery.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Discovery;

/// <summary>
/// Dependency injection registration for the Discovery module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddDiscoveryModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<DiscoveryDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.UseNetTopologySuite();
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(DiscoveryDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", DiscoveryDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IRecipientServiceAreaService, RecipientServiceAreaService>();
        services.AddScoped<IOfferDiscoveryService, OfferDiscoveryService>();

        return services;
    }
}
