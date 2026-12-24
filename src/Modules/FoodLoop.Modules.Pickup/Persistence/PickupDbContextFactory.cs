using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Pickup.Persistence;

/// <summary>
/// Design-time factory enabling EF Core CLI migrations for <see cref="PickupDbContext"/>.
/// </summary>
public sealed class PickupDbContextFactory : IDesignTimeDbContextFactory<PickupDbContext>
{
    public PickupDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<PickupDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PickupDbContext.Schema));

        return new PickupDbContext(optionsBuilder.Options);
    }
}
