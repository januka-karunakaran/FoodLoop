using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Infrastructure;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Organizations;

/// <summary>
/// Dependency injection registration for the Organizations module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddOrganizationsModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<OrganizationsDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(OrganizationsDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OrganizationsDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<OrganizationsStorageOptions>();
        services.AddSingleton<IPrivateEvidenceStorage, LocalPrivateEvidenceStorage>();
        services.AddScoped<IOrganizationAuditLogger, OrganizationAuditLogger>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IVerificationEvidenceService, VerificationEvidenceService>();
        services.AddScoped<IOrganizationEligibilityService, OrganizationEligibilityService>();
        services.TryAddSingleton<IOrganizationInvitationSender, LoggingOrganizationInvitationSender>();
        services.AddScoped<IOrganizationInvitationService, OrganizationInvitationService>();
        services.AddScoped<IOrganizationPermissionResolver, OrganizationPermissionResolver>();
        services.AddScoped<IDonorOrganizationGuard, DonorOrganizationGuard>();
        services.AddScoped<IRecipientOrganizationGuard, RecipientOrganizationGuard>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IOrganizationModerationService, OrganizationModerationService>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IOrganizationMemberAccountReader, OrganizationMemberAccountReader>();

        return services;
    }
}
