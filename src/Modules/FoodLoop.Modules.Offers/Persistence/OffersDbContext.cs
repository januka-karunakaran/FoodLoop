using FoodLoop.Modules.Offers.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Persistence;

/// <summary>
/// EF Core DbContext for the Offers module using the dedicated 'offers' PostgreSQL schema.
/// </summary>
public sealed class OffersDbContext(DbContextOptions<OffersDbContext> options) : DbContext(options)
{
    public const string Schema = "offers";

    public DbSet<FoodCategoryDefinition> FoodCategories => Set<FoodCategoryDefinition>();

    public DbSet<MeasurementUnitDefinition> MeasurementUnits => Set<MeasurementUnitDefinition>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<FoodCategoryDefinition>(entity =>
        {
            entity.ToTable("food_categories", Schema);
            entity.HasKey(e => e.Category);
            entity.Property(e => e.Category).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DisplayName).HasMaxLength(120).IsRequired();
            entity.Property(e => e.RequiresColdChainByDefault).IsRequired();
            entity.Property(e => e.AllowedUnitsCsv).HasMaxLength(256).IsRequired();

            entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ix_food_categories_code");
            entity.HasData(FoodCategoryUnitCatalog.Categories);
        });

        modelBuilder.Entity<MeasurementUnitDefinition>(entity =>
        {
            entity.ToTable("measurement_units", Schema);
            entity.HasKey(e => e.Unit);
            entity.Property(e => e.Unit).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Code).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Symbol).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DisplayName).HasMaxLength(80).IsRequired();

            entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ix_measurement_units_code");
            entity.HasData(FoodCategoryUnitCatalog.Units);
        });
    }
}
