using FoodLoop.Modules.Pickup.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Pickup.Persistence;

/// <summary>
/// EF Core persistence context for the Pickup module ('pickup' schema).
/// </summary>
public sealed class PickupDbContext(DbContextOptions<PickupDbContext> options) : DbContext(options)
{
    public const string Schema = "pickup";

    public DbSet<PickupCollection> Pickups => Set<PickupCollection>();
    public DbSet<PickupAuditRecord> PickupAuditRecords => Set<PickupAuditRecord>();

    public override int SaveChanges()
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAuditRecordsAreAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAuditRecordsAreAppendOnly()
    {
        var mutated = ChangeTracker.Entries<PickupAuditRecord>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (mutated)
        {
            throw new InvalidOperationException("Pickup audit records are append-only and cannot be modified or deleted.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<PickupCollection>(entity =>
        {
            entity.ToTable("pickups", Schema, t =>
            {
                t.HasCheckConstraint("ck_pickups_expected_quantity_positive", "\"ExpectedQuantity\" > 0");
                t.HasCheckConstraint("ck_pickups_window_valid", "\"ScheduledEndUtc\" > \"ScheduledStartUtc\"");
            });

            entity.HasKey(e => e.Id);
            entity.Property(e => e.ClaimId).IsRequired();
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.RecipientOrganizationId).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.ExpectedQuantity).HasPrecision(18, PickupCollection.QuantityScale).IsRequired();
            entity.Property(e => e.ActualCollectedQuantity).HasPrecision(18, PickupCollection.QuantityScale);
            entity.Property(e => e.UnitCode).HasMaxLength(PickupCollection.MaxUnitCodeLength).IsRequired();
            entity.Property(e => e.CancellationReason).HasMaxLength(PickupCollection.MaxReasonLength);
            entity.Property(e => e.PartialCollectionReason).HasMaxLength(PickupCollection.MaxReasonLength);
            entity.Property(e => e.PickupCodeHash).HasMaxLength(PickupCollection.MaxCodeHashLength);
            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken();

            entity.HasIndex(e => e.ClaimId).IsUnique();
            entity.HasIndex(e => new { e.RecipientOrganizationId, e.Status });
            entity.HasIndex(e => new { e.DonorOrganizationId, e.Status });
            entity.HasIndex(e => e.AssignedCollectorAccountId);
        });

        modelBuilder.Entity<PickupAuditRecord>(entity =>
        {
            entity.ToTable("pickup_audit_records", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.PreviousStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.NewStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Summary).HasMaxLength(PickupAuditRecord.MaxSummaryLength).IsRequired();
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasIndex(e => new { e.PickupId, e.OccurredAtUtc });
            entity.HasIndex(e => e.ClaimId);
        });
    }
}
