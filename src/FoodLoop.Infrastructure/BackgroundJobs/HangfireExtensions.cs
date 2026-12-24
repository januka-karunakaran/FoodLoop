using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.Infrastructure.BackgroundJobs;

public static class HangfireExtensions
{
    public static IServiceCollection AddFoodLoopHangfire(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString)
    {
        var options = configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>()
            ?? new HangfireOptions();

        services.AddOptions<HangfireOptions>()
            .BindConfiguration(HangfireOptions.SectionName);

        if (!options.Enabled)
        {
            return services;
        }

        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseFilter(new AutomaticRetryAttribute
            {
                Attempts = 3,
                DelaysInSeconds = [10, 30, 60]
            })
            .UsePostgreSqlStorage(
                storage => storage.UseNpgsqlConnection(connectionString),
                new PostgreSqlStorageOptions
                {
                    SchemaName = options.SchemaName,
                    PrepareSchemaIfNecessary = true
                }));

        if (options.EnableServer)
        {
            services.AddHangfireServer(server =>
            {
                server.WorkerCount = options.WorkerCount;
            });
        }

        return services;
    }

    public static WebApplication UseFoodLoopHangfireDashboard(
        this WebApplication app,
        IConfiguration configuration)
    {
        var options = configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>()
            ?? new HangfireOptions();

        if (!options.Enabled || !options.EnableDashboard)
        {
            return app;
        }

        app.UseHangfireDashboard(options.DashboardPath, new DashboardOptions
        {
            Authorization = [new HangfireAdminDashboardAuthorizationFilter()]
        });

        return app;
    }
}
