using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Infrastructure.Persistence;

/// <summary>
/// Design-time factory for generating and inspecting EF Core migrations without a live database.
/// </summary>
public sealed class FoodLoopDbContextFactory : IDesignTimeDbContextFactory<FoodLoopDbContext>
{
    public FoodLoopDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("FOODLOOP_DESIGNTIME_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=foodloop_design;Username=postgres;Password=design_time_only";

        var optionsBuilder = new DbContextOptionsBuilder<FoodLoopDbContext>();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql =>
            {
                npgsql.UseNetTopologySuite();
                npgsql.MigrationsAssembly(typeof(FoodLoopDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FoodLoopDbContext.PlatformSchema);
            });

        return new FoodLoopDbContext(optionsBuilder.Options);
    }
}
