using FoodLoop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FoodLoop.Infrastructure;

/// <summary>
/// Infrastructure persistence registration extensions.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddFoodLoopPersistence(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString);
        dataSourceBuilder.UseNetTopologySuite();
        var dataSource = dataSourceBuilder.Build();

        services.AddSingleton(dataSource);

        services.AddDbContext<FoodLoopDbContext>((sp, options) =>
        {
            var ds = sp.GetRequiredService<NpgsqlDataSource>();
            options.UseNpgsql(
                ds,
                npgsql =>
                {
                    npgsql.UseNetTopologySuite();
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(FoodLoopDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FoodLoopDbContext.PlatformSchema);
                });
        });

        return services;
    }
}
