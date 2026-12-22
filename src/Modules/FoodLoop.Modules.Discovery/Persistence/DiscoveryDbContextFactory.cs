using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Discovery.Persistence;

/// <summary>
/// Design-time factory for generating Discovery module EF Core migrations without a live database.
/// </summary>
public sealed class DiscoveryDbContextFactory : IDesignTimeDbContextFactory<DiscoveryDbContext>
{
    public DiscoveryDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<DiscoveryDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql =>
            {
                npgsql.UseNetTopologySuite();
                npgsql.MigrationsAssembly(typeof(DiscoveryDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", DiscoveryDbContext.Schema);
            });

        return new DiscoveryDbContext(optionsBuilder.Options);
    }
}
