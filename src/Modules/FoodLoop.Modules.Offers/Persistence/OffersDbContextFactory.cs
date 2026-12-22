using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Offers.Persistence;

/// <summary>
/// Design-time factory for generating Offers module EF Core migrations without a live database.
/// </summary>
public sealed class OffersDbContextFactory : IDesignTimeDbContextFactory<OffersDbContext>
{
    public OffersDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<OffersDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql =>
            {
                npgsql.UseNetTopologySuite();
                npgsql.MigrationsAssembly(typeof(OffersDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OffersDbContext.Schema);
            });

        return new OffersDbContext(optionsBuilder.Options);
    }
}
