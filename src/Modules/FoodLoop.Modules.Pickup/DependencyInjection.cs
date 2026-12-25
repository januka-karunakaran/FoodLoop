using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Pickup;

/// <summary>
/// Dependency injection registration for the Pickup module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPickupModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<PickupDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(PickupDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PickupDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IPickupRepository, PickupRepository>();
        services.AddScoped<IPickupService, PickupService>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IPickupIssueContextReader, PickupIssueContextReader>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IPickupReminderSource, PickupReminderSource>();

        return services;
    }
}
