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

    public DbSet<OfferAuditRecord> OfferAuditRecords => Set<OfferAuditRecord>();

    public DbSet<OfferPhoto> OfferPhotos => Set<OfferPhoto>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAuditRecordsAreAppendOnly()
    {
        var mutated = ChangeTracker.Entries<OfferAuditRecord>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (mutated)
        {
            throw new InvalidOperationException("Offer audit records are append-only and cannot be modified or deleted.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("postgis");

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
            entity.Property(e => e.PickupLocation).HasColumnType("geography (point)");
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

            entity.HasIndex(e => e.PickupLocation)
                .HasMethod("gist")
                .HasDatabaseName("ix_food_offers_pickup_location_gist");
        });

        modelBuilder.Entity<OfferAuditRecord>(entity =>
        {
            entity.ToTable("offer_audit_records", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.ActorAccountId);
            entity.Property(e => e.EventType).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.PreviousStatus).HasConversion<string>().HasMaxLength(64);
            entity.Property(e => e.NewStatus).HasConversion<string>().HasMaxLength(64).IsRequired();

            entity.Property(e => e.PreviousTotalQuantity).HasPrecision(18, FoodOffer.QuantityScale);
            entity.Property(e => e.NewTotalQuantity).HasPrecision(18, FoodOffer.QuantityScale).IsRequired();
            entity.Property(e => e.PreviousReservedQuantity).HasPrecision(18, FoodOffer.QuantityScale);
            entity.Property(e => e.NewReservedQuantity).HasPrecision(18, FoodOffer.QuantityScale).IsRequired();

            entity.Property(e => e.Summary).HasMaxLength(OfferAuditRecord.MaxSummaryLength).IsRequired();
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasOne<FoodOffer>()
                .WithMany()
                .HasForeignKey(e => e.OfferId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.OfferId, e.OccurredAtUtc })
                .HasDatabaseName("ix_offer_audit_records_offer_occurred");
        });

        modelBuilder.Entity<OfferPhoto>(entity =>
        {
            entity.ToTable("offer_photos", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.UploadedByAccountId).IsRequired();
            entity.Property(e => e.ObjectKey).HasMaxLength(256).IsRequired();
            entity.Property(e => e.OriginalFileName).HasMaxLength(255).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.DeletedAtUtc);

            entity.HasOne<FoodOffer>()
                .WithMany()
                .HasForeignKey(e => e.OfferId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ObjectKey)
                .IsUnique()
                .HasDatabaseName("ix_offer_photos_object_key");

            entity.HasIndex(e => new { e.OfferId, e.DeletedAtUtc })
                .HasDatabaseName("ix_offer_photos_offer_deleted");
        });
    }
}
