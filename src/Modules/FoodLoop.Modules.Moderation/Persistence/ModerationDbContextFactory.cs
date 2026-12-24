using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Moderation.Persistence;

/// <summary>
/// Design-time factory enabling EF Core CLI migrations for <see cref="ModerationDbContext"/>.
/// </summary>
public sealed class ModerationDbContextFactory : IDesignTimeDbContextFactory<ModerationDbContext>
{
    public ModerationDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ModerationDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ModerationDbContext.Schema));

        return new ModerationDbContext(optionsBuilder.Options);
    }
}
