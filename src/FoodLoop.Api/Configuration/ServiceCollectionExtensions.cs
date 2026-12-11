using FoodLoop.Api.Options;

namespace FoodLoop.Api.Configuration;

/// <summary>
/// Dependency injection and startup configuration validation extensions for FoodLoop.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddFoodLoopConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<FoodSafetyOptions>()
            .Bind(configuration.GetSection(FoodSafetyOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                options =>
                {
                    try
                    {
                        TimeZoneInfo.FindSystemTimeZoneById(options.DisplayTimeZone);
                        return true;
                    }
                    catch (TimeZoneNotFoundException)
                    {
                        return false;
                    }
                },
                "FoodSafety:DisplayTimeZone must be a valid system or IANA time zone identifier.")
            .ValidateOnStart();

        services.AddOptions<AuthRateLimitOptions>()
            .Bind(configuration.GetSection(AuthRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
