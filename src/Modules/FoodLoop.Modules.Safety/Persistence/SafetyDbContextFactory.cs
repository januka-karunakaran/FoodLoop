using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Safety.Persistence;

/// <summary>
/// Design-time factory for generating Safety module EF Core migrations without a live database.
/// </summary>
public sealed class SafetyDbContextFactory : IDesignTimeDbContextFactory<SafetyDbContext>
{
    public SafetyDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SafetyDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(SafetyDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", SafetyDbContext.Schema);
            });

        return new SafetyDbContext(optionsBuilder.Options);
    }
}
