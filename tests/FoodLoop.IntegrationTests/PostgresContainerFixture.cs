using FoodLoop.Infrastructure.Persistence;
using FoodLoop.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace FoodLoop.IntegrationTests;

/// <summary>
/// Shared Testcontainers PostgreSQL + PostGIS fixture for integration tests.
/// </summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgis/postgis:17-3.5-alpine")
        .WithDatabase("foodloop_integration")
        .WithUsername("postgres")
        .WithPassword("integration_test_pw")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var dbContext = CreateDbContext();
        await dbContext.Database.MigrateAsync();

        await using var identityDbContext = CreateIdentityDbContext();
        await identityDbContext.Database.MigrateAsync();
    }

    public IdentityDbContext CreateIdentityDbContext()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(
                ConnectionString,
                npgsql =>
                {
                    npgsql.MigrationsAssembly(typeof(IdentityDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityDbContext.Schema);
                })
            .Options;

        return new IdentityDbContext(options);
    }

    public FoodLoopDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FoodLoopDbContext>()
            .UseNpgsql(
                ConnectionString,
                npgsql =>
                {
                    npgsql.UseNetTopologySuite();
                    npgsql.MigrationsAssembly(typeof(FoodLoopDbContext).Assembly.FullName);
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FoodLoopDbContext.PlatformSchema);
                })
            .Options;

        return new FoodLoopDbContext(options);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationTestCollection : ICollectionFixture<PostgresContainerFixture>
{
    public const string Name = "Integration";
}
