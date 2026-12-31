using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Offers;

/// <summary>
/// Dependency injection registration for the Offers module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddOffersModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<OffersDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.UseNetTopologySuite();
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(OffersDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OffersDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IOfferSafetyPolicy, BlockingDefaultOfferSafetyPolicy>();
        services.TryAddScoped<IOfferListingRestrictionPolicy, DefaultOfferListingRestrictionPolicy>();
        services.AddScoped<IOfferAuditLogger, OfferAuditLogger>();
        services.AddScoped<IOfferReferenceDataService, OfferReferenceDataService>();
        services.AddScoped<IOfferService, OfferService>();
        services.AddScoped<IOfferDiscoveryReadSource, OfferDiscoveryReadSource>();
        services.AddScoped<IOfferInventoryReservationStore, OfferInventoryReservationStore>();
        services.AddScoped<IOfferPrivatePickupReader, OfferPrivatePickupReader>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IOfferIssueContextReader, OfferIssueContextReader>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IOfferModerationActionService, OfferModerationActionService>();
        services.AddScoped<IQuantityMetricsReadSource, OfferQuantityMetricsReadSource>();
        services.AddScoped<IOfferImpactReadSource, OfferImpactReadSource>();
        services.AddScoped<IOfferExpiryService, OfferExpiryService>();
        services.AddOptions<OfferPhotoUploadOptions>();
        services.AddScoped<IOfferPhotoService, OfferPhotoService>();

        return services;
    }
}
