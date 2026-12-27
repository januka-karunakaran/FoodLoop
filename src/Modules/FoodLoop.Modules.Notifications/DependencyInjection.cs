using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Options;
using FoodLoop.Modules.Notifications.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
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

        services.AddOptions<NotificationEmailOptions>();

        services.TryAddSingleton<LocalFakeNotificationEmailTransport>();
        services.TryAddSingleton<INotificationEmailTransport>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<NotificationEmailOptions>>().Value;
            return opts.Provider.Equals(NotificationEmailOptions.SmtpProvider, StringComparison.OrdinalIgnoreCase)
                ? ActivatorUtilities.CreateInstance<SmtpNotificationEmailTransport>(sp)
                : sp.GetRequiredService<LocalFakeNotificationEmailTransport>();
        });
        services.AddScoped<INotificationEmailDispatcher, NotificationEmailDispatcher>();
        services.AddScoped<INotificationOutboxWorkerRepository, NotificationOutboxWorkerRepository>();
        services.AddScoped<INotificationOutboxWorkerService, NotificationOutboxWorkerService>();
        services.AddScoped<INotificationReminderService, NotificationReminderService>();
        services.AddScoped<INotificationPreferenceRepository, NotificationPreferenceRepository>();
        services.AddScoped<INotificationPreferenceService, NotificationPreferenceService>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IMatchingOfferAlertPublisher, MatchingOfferAlertService>();
        services.AddScoped<INotificationObservabilityService, NotificationObservabilityService>();

        return services;
    }
}
