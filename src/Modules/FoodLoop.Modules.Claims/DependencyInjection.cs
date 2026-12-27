using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Claims;

/// <summary>
/// Dependency injection registration for the Claims module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddClaimsModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<ClaimsDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(ClaimsDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ClaimsDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<ClaimOptions>();
        services.AddScoped<IClaimReservationRepository, ClaimReservationRepository>();
        services.AddScoped<IClaimQueryRepository, ClaimQueryRepository>();
        services.AddScoped<IClaimDecisionRepository, ClaimDecisionRepository>();
        services.AddScoped<IReservationExpiryRepository, ReservationExpiryRepository>();
        services.AddScoped<IClaimService, ClaimService>();
        services.AddScoped<IClaimQueryService, ClaimQueryService>();
        services.AddScoped<IClaimDecisionService, ClaimDecisionService>();
        services.AddScoped<IReservationExpiryService, ReservationExpiryService>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IOfferUncollectedReservationPolicy, OfferUncollectedReservationPolicy>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IAcceptedClaimPickupReader, AcceptedClaimPickupReader>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IPickupCompletionCoordinator, PickupCompletionCoordinator>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IExpiryReminderSource, ClaimExpiryReminderSource>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IDonationHistoryReadSource, ClaimDonationHistoryReadSource>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IClaimImpactReadSource, ClaimImpactReadSource>();

        return services;
    }
}
