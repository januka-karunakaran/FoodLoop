using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace FoodLoop.IntegrationTests;

/// <summary>
/// WebApplicationFactory wired to the live Testcontainers PostgreSQL + PostGIS instance.
/// </summary>
public sealed class FoodLoopApiFactory(PostgresContainerFixture fixture) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:ConnectionString", fixture.ConnectionString);
        builder.UseSetting("Hangfire:Enabled", "true");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:ConnectionString"] = fixture.ConnectionString,
                ["Hangfire:Enabled"] = "true"
            });
        });
    }
}
