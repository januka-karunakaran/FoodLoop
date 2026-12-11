using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodLoop.Modules.Organizations.Persistence;

/// <summary>
/// Design-time factory for generating Organizations module EF Core migrations without a live database.
/// </summary>
public sealed class OrganizationsDbContextFactory : IDesignTimeDbContextFactory<OrganizationsDbContext>
{
    public OrganizationsDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<OrganizationsDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=foodloop;Username=postgres;Password=postgres",
            npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(OrganizationsDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OrganizationsDbContext.Schema);
            });

        return new OrganizationsDbContext(optionsBuilder.Options);
    }
}
