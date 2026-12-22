using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Claims.Persistence;

/// <summary>
/// Design-time factory for generating Claims module EF Core migrations without a live database.
/// </summary>
public sealed class ClaimsDbContextFactory : IDesignTimeDbContextFactory<ClaimsDbContext>
{
    public ClaimsDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ClaimsDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(ClaimsDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ClaimsDbContext.Schema);
            });

        return new ClaimsDbContext(optionsBuilder.Options);
    }
}
