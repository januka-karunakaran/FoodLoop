using FoodLoop.Modules.Discovery.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Discovery.Persistence;

/// <summary>
/// EF Core DbContext for the Discovery module using the dedicated 'discovery' PostgreSQL + PostGIS schema.
/// </summary>
public sealed class DiscoveryDbContext(DbContextOptions<DiscoveryDbContext> options) : DbContext(options)
{
    public const string Schema = "discovery";

    public DbSet<RecipientServiceArea> RecipientServiceAreas => Set<RecipientServiceArea>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("postgis");

        modelBuilder.Entity<RecipientServiceArea>(entity =>
        {
            entity.ToTable("recipient_service_areas", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.RecipientOrganizationId).IsRequired();
            entity.Property(e => e.Mode).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.CenterLatitude).IsRequired();
            entity.Property(e => e.CenterLongitude).IsRequired();
            entity.Property(e => e.CenterPoint).HasColumnType("geography (point)").IsRequired();
            entity.Property(e => e.RadiusMeters);
            entity.Property(e => e.ServicePolygon).HasColumnType("geography (polygon)");
            entity.Property(e => e.UpdatedByAccountId).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();

            entity.HasIndex(e => e.RecipientOrganizationId)
                .IsUnique()
                .HasDatabaseName("ix_recipient_service_areas_org_id");

            entity.HasIndex(e => e.CenterPoint)
                .HasMethod("gist")
                .HasDatabaseName("ix_recipient_service_areas_center_gist");

            entity.HasIndex(e => e.ServicePolygon)
                .HasMethod("gist")
                .HasDatabaseName("ix_recipient_service_areas_polygon_gist");
        });
    }
}
