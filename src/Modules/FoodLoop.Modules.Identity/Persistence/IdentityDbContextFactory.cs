using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Identity.Persistence;

/// <summary>
/// Design-time factory for generating and inspecting Identity module EF Core migrations.
/// </summary>
public sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("FOODLOOP_DESIGNTIME_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=foodloop_design;Username=postgres;Password=design_time_only";

        var optionsBuilder = new DbContextOptionsBuilder<IdentityDbContext>();
        optionsBuilder.UseNpgsql(
            connectionString,
            npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(IdentityDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityDbContext.Schema);
            });

        return new IdentityDbContext(optionsBuilder.Options);
    }
}
