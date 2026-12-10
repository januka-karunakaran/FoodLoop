using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Infrastructure.Persistence;

/// <summary>
/// Primary Entity Framework Core 10 database context for FoodLoop backed by PostgreSQL + PostGIS.
/// </summary>
public sealed class FoodLoopDbContext(DbContextOptions<FoodLoopDbContext> options) : DbContext(options)
{
    public const string PlatformSchema = "platform";

    public DbSet<SystemBaselineMetadata> SystemBaselineMetadata => Set<SystemBaselineMetadata>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("postgis");

        modelBuilder.Entity<SystemBaselineMetadata>(entity =>
        {
            entity.ToTable("system_baseline_metadata", PlatformSchema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Key).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Value).HasMaxLength(512).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.HasIndex(e => e.Key).IsUnique();
        });
    }
}
