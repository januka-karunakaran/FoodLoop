using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DatabaseIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task Migrations_ShouldApplyCleanlyAndEnablePostGis()
    {
        await using var dbContext = fixture.CreateDbContext();

        var pending = await dbContext.Database.GetPendingMigrationsAsync();
        var applied = await dbContext.Database.GetAppliedMigrationsAsync();

        Assert.Empty(pending);
        Assert.Contains(applied, m => m.EndsWith("_InitialBaseline", StringComparison.Ordinal));

        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT PostGIS_Version();", conn);
        var version = await cmd.ExecuteScalarAsync() as string;

        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    [Fact]
    public async Task SystemBaselineMetadata_ShouldPersistAndQueryInPostgres()
    {
        var key = $"integration-probe-{Guid.NewGuid():N}";
        await using (var writeContext = fixture.CreateDbContext())
        {
            writeContext.SystemBaselineMetadata.Add(new SystemBaselineMetadata
            {
                Id = Guid.NewGuid(),
                Key = key,
                Value = "verified",
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await writeContext.SaveChangesAsync();
        }

        await using var readContext = fixture.CreateDbContext();
        var persisted = await readContext.SystemBaselineMetadata
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Key == key);

        Assert.NotNull(persisted);
        Assert.Equal("verified", persisted.Value);
    }

    [Fact]
    public async Task HealthReady_ShouldReturn200HealthyAgainstRealPostgres()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task SystemInfo_ShouldReturn200WithModules()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/system/info");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("FoodLoop.Api", body.GetProperty("service").GetString());
    }
}
