using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Notifications;

/// <summary>
/// Dependency injection registration for the Notifications module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<NotificationsDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(NotificationsDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<INotificationEventPublisher, NotificationEventPublisher>();
        services.AddScoped<INotificationQueryService, NotificationQueryService>();

        return services;
    }
}
