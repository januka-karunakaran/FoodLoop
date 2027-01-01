using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Moderation;

/// <summary>
/// Dependency injection registration for the Moderation module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddModerationModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<ModerationDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(ModerationDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ModerationDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IIssueReportRepository, IssueReportRepository>();
        services.AddScoped<IIssueReportingService, IssueReportingService>();
        services.AddScoped<IPlatformPolicyRepository, PlatformPolicyRepository>();
        services.AddScoped<IPlatformPolicyService, PlatformPolicyService>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IModerationMetricsReadSource, ModerationMetricsReadSource>();
        return services;
    }
}
