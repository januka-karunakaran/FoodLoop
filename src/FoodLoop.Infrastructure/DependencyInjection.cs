using FoodLoop.Infrastructure.Persistence;
using FoodLoop.Infrastructure.Storage;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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

    public static IServiceCollection AddFoodLoopPrivateObjectStorage(
        this IServiceCollection services,
        Action<PrivateObjectStorageOptions>? configure = null)
    {
        var optionsBuilder = services.AddOptions<PrivateObjectStorageOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        services.AddSingleton<IPrivateObjectStorage>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<PrivateObjectStorageOptions>>();
            var timeProvider = sp.GetService<TimeProvider>();

            var useS3 = string.Equals(opts.Value.Provider, "S3", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(opts.Value.ServiceUrl)
                && !string.IsNullOrWhiteSpace(opts.Value.AccessKeyId)
                && !string.IsNullOrWhiteSpace(opts.Value.SecretAccessKey);

            if (useS3)
            {
                var httpClient = new HttpClient(new SocketsHttpHandler
                {
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
                });
                return new S3CompatibleObjectStorage(httpClient, opts, timeProvider);
            }

            return new LocalPrivateObjectStorage(opts, timeProvider);
        });

        return services;
    }
}
