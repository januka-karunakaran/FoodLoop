using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace FoodLoop.Modules.Identity;

/// <summary>
/// Dependency injection registration for the Identity module.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        string connectionString,
        int maxPoolSize = 50,
        int commandTimeoutSeconds = 30)
    {
        var csBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize
        };

        services.AddDbContext<IdentityDbContext>(options =>
        {
            options.UseNpgsql(
                csBuilder.ConnectionString,
                npgsql =>
                {
                    npgsql.CommandTimeout(commandTimeoutSeconds);
                    npgsql.MigrationsAssembly(typeof(IdentityDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityDbContext.Schema);
                });
        });

        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<IdentitySecurityOptions>()
            .BindConfiguration(IdentitySecurityOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<JwtTokenOptions>()
            .BindConfiguration(JwtTokenOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.Configure<PasswordHasherOptions>(options =>
        {
            options.CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3;
            options.IterationCount = 120_000;
        });

        services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
        services.AddScoped<IPasswordPolicyValidator, PasswordPolicyValidator>();
        services.AddScoped<IAccountPasswordService, AccountPasswordService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<ITokenSessionService, TokenSessionService>();
        services.AddScoped<IAuthAuditLogger, AuthAuditLogger>();
        services.AddScoped<FoodLoop.SharedKernel.Contracts.IUserEmailLookup, UserEmailLookup>();
        services.TryAddScoped<IEmailVerificationSender, LoggingEmailVerificationSender>();
        services.AddScoped<IEmailVerificationService, EmailVerificationService>();
        services.TryAddScoped<IPasswordResetSender, LoggingPasswordResetSender>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        services.AddScoped<ILoginService, LoginService>();

        return services;
    }
}
