using FoodLoop.Infrastructure;
using FoodLoop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FoodLoop.UnitTests;

public sealed class PersistenceTests
{
    [Fact]
    public void DesignTimeFactory_ShouldCreateDbContextWithPostGisAndNoPendingModelChanges()
    {
        var factory = new FoodLoopDbContextFactory();
        using var context = factory.CreateDbContext([]);

        var migrations = context.Database.GetMigrations().ToArray();

        Assert.NotEmpty(migrations);
        Assert.Contains(migrations, m => m.EndsWith("_InitialBaseline", StringComparison.Ordinal));
        Assert.False(context.Database.HasPendingModelChanges());

        var entityType = context.Model.FindEntityType(typeof(SystemBaselineMetadata));
        Assert.NotNull(entityType);
        Assert.Equal("system_baseline_metadata", entityType.GetTableName());
        Assert.Equal(FoodLoopDbContext.PlatformSchema, entityType.GetSchema());
    }

    [Fact]
    public void AddFoodLoopPersistence_ShouldRegisterDataSourceAndDbContext()
    {
        var services = new ServiceCollection();
        services.AddFoodLoopPersistence(
            "Host=localhost;Port=5432;Database=foodloop_test;Username=postgres;Password=synthetic_test_pw",
            maxPoolSize: 20,
            commandTimeoutSeconds: 15);

        using var provider = services.BuildServiceProvider();

        var dataSource = provider.GetService<NpgsqlDataSource>();
        using var scope = provider.CreateScope();
        var dbContext = scope.ServiceProvider.GetService<FoodLoopDbContext>();

        Assert.NotNull(dataSource);
        Assert.NotNull(dbContext);
        Assert.Equal(15, dbContext.Database.GetCommandTimeout());
    }
}
