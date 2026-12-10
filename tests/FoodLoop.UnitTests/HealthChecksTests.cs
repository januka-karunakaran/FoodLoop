using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FoodLoop.UnitTests;

public sealed class HealthChecksTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthChecksTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task LivenessEndpoint_ShouldReturn200EvenWhenDatabaseIsUnavailable()
    {
        var client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Database:ConnectionString"] = "Host=127.0.0.1;Port=59999;Database=unavailable;Username=postgres;Password=synthetic_pw"
                    });
                });
            })
            .CreateClient();

        var response = await client.GetAsync("/health/live");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ReadinessEndpoint_ShouldReturn503AndNotLeakConnectionStringWhenDatabaseIsUnavailable()
    {
        const string sentinelSecret = "synthetic_sentinel_password_123";
        var client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Database:ConnectionString"] = $"Host=127.0.0.1;Port=59999;Database=unavailable;Username=postgres;Password={sentinelSecret}"
                    });
                });
            })
            .CreateClient();

        var response = await client.GetAsync("/health/ready");
        var rawBody = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(sentinelSecret, rawBody, StringComparison.Ordinal);

        var body = JsonSerializer.Deserialize<JsonElement>(rawBody);
        Assert.Equal("Unhealthy", body.GetProperty("status").GetString());
        Assert.Contains(
            body.GetProperty("checks").EnumerateArray(),
            c => c.GetProperty("name").GetString() == "postgres" &&
                 c.GetProperty("status").GetString() == "Unhealthy");
    }

    [Fact]
    public async Task ReadinessEndpoint_ShouldReturn200WhenDependenciesAreHealthy()
    {
        var client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IHealthCheck>();
                    services.Configure<HealthCheckServiceOptions>(options =>
                    {
                        options.Registrations.Clear();
                        options.Registrations.Add(new HealthCheckRegistration(
                            "postgres",
                            _ => new HealthyStubHealthCheck(),
                            failureStatus: null,
                            tags: ["ready"]));
                    });
                });
            })
            .CreateClient();

        var response = await client.GetAsync("/health/ready");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    private sealed class HealthyStubHealthCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Healthy("Healthy dependency."));
    }
}
