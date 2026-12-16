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

    public DbSet<FoodOffer> FoodOffers => Set<FoodOffer>();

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

        modelBuilder.Entity<FoodOffer>(entity =>
        {
            entity.ToTable("food_offers", Schema, table =>
            {
                table.HasCheckConstraint("ck_food_offers_total_qty_positive", "\"TotalQuantity\" > 0");
                table.HasCheckConstraint("ck_food_offers_reserved_nonnegative", "\"ReservedQuantity\" >= 0");
                table.HasCheckConstraint("ck_food_offers_collected_nonnegative", "\"CollectedQuantity\" >= 0");
                table.HasCheckConstraint("ck_food_offers_no_overallocation", "\"ReservedQuantity\" + \"CollectedQuantity\" <= \"TotalQuantity\"");
            });

            entity.HasKey(e => e.Id);
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.CreatedByAccountId).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(FoodOffer.MaxTitleLength).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(FoodOffer.MaxDescriptionLength).IsRequired();

            entity.Property(e => e.Category).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Unit).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(64).IsRequired();

            entity.Property(e => e.TotalQuantity).HasPrecision(18, FoodOffer.QuantityScale).IsRequired();
            entity.Property(e => e.ReservedQuantity).HasPrecision(18, FoodOffer.QuantityScale).IsRequired();
            entity.Property(e => e.CollectedQuantity).HasPrecision(18, FoodOffer.QuantityScale).IsRequired();
            entity.Ignore(e => e.AvailableQuantity);

            entity.Property(e => e.PickupWindowStartUtc);
            entity.Property(e => e.PickupWindowEndUtc);
            entity.Property(e => e.ExpiresAtUtc);
            entity.Property(e => e.PickupAddress).HasMaxLength(300);
            entity.Property(e => e.PickupCity).HasMaxLength(100);
            entity.Property(e => e.PickupDistrict).HasMaxLength(100);
            entity.Property(e => e.PickupLatitude);
            entity.Property(e => e.PickupLongitude);
            entity.Ignore(e => e.HasValidPickupLocationAndWindow);

            entity.Property(e => e.StorageCondition).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.AllergenInfo).HasMaxLength(500);
            entity.Property(e => e.HandlingNotes).HasMaxLength(1000);
            entity.Property(e => e.PreparedAtUtc);
            entity.Property(e => e.BestBeforeUtc);
            entity.Property(e => e.DonorSafetyAttestationConfirmed).IsRequired();
            entity.Ignore(e => e.HasSafetyDetails);

            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken().IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();
            entity.Property(e => e.PublishedAtUtc);
            entity.Property(e => e.CancellationReason).HasMaxLength(500);
            entity.Property(e => e.CancelledAtUtc);

            entity.HasIndex(e => new { e.DonorOrganizationId, e.Status })
                .HasDatabaseName("ix_food_offers_donor_status");
        });
    }
}
