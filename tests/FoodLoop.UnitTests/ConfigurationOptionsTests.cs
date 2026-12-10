using FoodLoop.Api.Configuration;
using FoodLoop.Api.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class ConfigurationOptionsTests
{
    private static Dictionary<string, string?> CreateValidSettings() => new()
    {
        ["Database:ConnectionString"] = "Host=localhost;Port=5432;Database=foodloop_test;Username=postgres;Password=synthetic_test_pw",
        ["Database:MaxPoolSize"] = "25",
        ["Database:CommandTimeoutSeconds"] = "30",
        ["Jwt:Issuer"] = "foodloop-test",
        ["Jwt:Audience"] = "foodloop-clients",
        ["Jwt:SigningKey"] = "synthetic-test-signing-key-at-least-32-characters",
        ["Jwt:AccessTokenMinutes"] = "15",
        ["Jwt:RefreshTokenDays"] = "14",
        ["Storage:Provider"] = "S3",
        ["Storage:BucketName"] = "foodloop-test-bucket",
        ["FoodSafety:DisplayTimeZone"] = "Asia/Colombo",
        ["FoodSafety:MaxClaimHoldMinutes"] = "120"
    };

    private static ServiceProvider BuildServiceProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var services = new ServiceCollection();
        services.AddFoodLoopConfiguration(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void ValidConfiguration_ShouldResolveAllTypedOptionsAndTimeProvider()
    {
        using var provider = BuildServiceProvider(CreateValidSettings());

        var db = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var jwt = provider.GetRequiredService<IOptions<JwtOptions>>().Value;
        var storage = provider.GetRequiredService<IOptions<StorageOptions>>().Value;
        var safety = provider.GetRequiredService<IOptions<FoodSafetyOptions>>().Value;
        var clock = provider.GetRequiredService<TimeProvider>();

        Assert.Equal(25, db.MaxPoolSize);
        Assert.Equal("foodloop-test", jwt.Issuer);
        Assert.Equal("foodloop-test-bucket", storage.BucketName);
        Assert.Equal("Asia/Colombo", safety.DisplayTimeZone);
        Assert.NotNull(clock);
    }

    [Fact]
    public void MissingDatabaseConnectionString_ShouldThrowOptionsValidationException()
    {
        var settings = CreateValidSettings();
        settings["Database:ConnectionString"] = "";

        using var provider = BuildServiceProvider(settings);

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
    }

    [Fact]
    public void ShortJwtSigningKey_ShouldThrowOptionsValidationException()
    {
        var settings = CreateValidSettings();
        settings["Jwt:SigningKey"] = "too-short";

        using var provider = BuildServiceProvider(settings);

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<JwtOptions>>().Value);
    }

    [Fact]
    public void InvalidDisplayTimeZone_ShouldThrowOptionsValidationException()
    {
        var settings = CreateValidSettings();
        settings["FoodSafety:DisplayTimeZone"] = "Invalid/Timezone_Does_Not_Exist";

        using var provider = BuildServiceProvider(settings);

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<FoodSafetyOptions>>().Value);
    }

    [Fact]
    public void OutOfRangePoolSize_ShouldThrowOptionsValidationException()
    {
        var settings = CreateValidSettings();
        settings["Database:MaxPoolSize"] = "9999";

        using var provider = BuildServiceProvider(settings);

        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
    }
}
