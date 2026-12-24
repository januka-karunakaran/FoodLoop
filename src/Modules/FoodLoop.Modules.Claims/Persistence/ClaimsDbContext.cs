using FoodLoop.Modules.Claims.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Claims.Persistence;

/// <summary>
/// EF Core DbContext for the Claims module using the dedicated 'claims' PostgreSQL schema.
/// </summary>
public sealed class ClaimsDbContext(DbContextOptions<ClaimsDbContext> options) : DbContext(options)
{
    public const string Schema = "claims";

    public DbSet<Claim> Claims => Set<Claim>();

    public DbSet<InventoryReservation> InventoryReservations => Set<InventoryReservation>();

    public DbSet<ClaimAuditRecord> ClaimAuditRecords => Set<ClaimAuditRecord>();

    public DbSet<ClaimOutboxEvent> ClaimOutboxEvents => Set<ClaimOutboxEvent>();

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
        var mutated = ChangeTracker.Entries<ClaimAuditRecord>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (mutated)
        {
            throw new InvalidOperationException("Claim audit records are append-only and cannot be modified or deleted.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Claim>(entity =>
        {
            entity.ToTable("claims", Schema, t =>
            {
                t.HasCheckConstraint("ck_claims_quantity_positive", "\"ClaimedQuantity\" > 0");
                t.HasCheckConstraint("ck_claims_hold_before_or_eq_pickup_deadline", "\"HoldExpiresAtUtc\" <= \"PickupDeadlineUtc\"");
            });

            entity.HasKey(e => e.Id);

            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.RecipientOrganizationId).IsRequired();
            entity.Property(e => e.ClaimedByAccountId).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.ClaimedQuantity).HasPrecision(18, Claim.QuantityScale).IsRequired();
            entity.Property(e => e.UnitCode).HasMaxLength(Claim.MaxUnitCodeLength).IsRequired();
            entity.Property(e => e.PickupDeadlineUtc).IsRequired();
            entity.Property(e => e.AcceptedAtUtc);
            entity.Property(e => e.RejectionReason).HasMaxLength(Claim.MaxCancellationReasonLength);
            entity.Property(e => e.RejectedAtUtc);
            entity.Property(e => e.HoldExpiresAtUtc).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(Claim.MaxIdempotencyKeyLength);
            entity.Property(e => e.PayloadFingerprint).HasMaxLength(Claim.MaxFingerprintLength);
            entity.Property(e => e.CancellationReason).HasMaxLength(Claim.MaxCancellationReasonLength);
            entity.Property(e => e.CancelledAtUtc);
            entity.Property(e => e.CollectedAtUtc);
            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken().IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();
            entity.Property(e => e.CreatedByAccountId).IsRequired();
            entity.Property(e => e.UpdatedByAccountId).IsRequired();

            entity.HasIndex(e => new { e.OfferId, e.Status })
                .HasDatabaseName("ix_claims_offer_status");

            entity.HasIndex(e => new { e.RecipientOrganizationId, e.Status })
                .HasDatabaseName("ix_claims_recipient_status");

            entity.HasIndex(e => new { e.DonorOrganizationId, e.Status })
                .HasDatabaseName("ix_claims_donor_status");

            entity.HasIndex(e => new { e.RecipientOrganizationId, e.IdempotencyKey })
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL")
                .HasDatabaseName("ix_claims_recipient_idempotency_key");
        });

        modelBuilder.Entity<InventoryReservation>(entity =>
        {
            entity.ToTable("inventory_reservations", Schema, t =>
            {
                t.HasCheckConstraint("ck_inventory_reservations_quantity_positive", "\"ReservedQuantity\" > 0");
            });

            entity.HasKey(e => e.Id);

            entity.Property(e => e.ClaimId).IsRequired();
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.ReservedQuantity).HasPrecision(18, Claim.QuantityScale).IsRequired();
            entity.Property(e => e.UnitCode).HasMaxLength(Claim.MaxUnitCodeLength).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.Property(e => e.ReleasedAtUtc);
            entity.Property(e => e.ConsumedAtUtc);
            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken().IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();

            entity.HasOne<Claim>()
                .WithOne()
                .HasForeignKey<InventoryReservation>(e => e.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ClaimId)
                .IsUnique()
                .HasDatabaseName("ix_inventory_reservations_claim_id");

            entity.HasIndex(e => new { e.OfferId, e.Status })
                .HasDatabaseName("ix_inventory_reservations_offer_status");
        });

        modelBuilder.Entity<ClaimAuditRecord>(entity =>
        {
            entity.ToTable("claim_audit_records", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ClaimId).IsRequired();
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.ActorAccountId);
            entity.Property(e => e.EventType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.PreviousStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.NewStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Quantity).HasPrecision(18, Claim.QuantityScale).IsRequired();
            entity.Property(e => e.Summary).HasMaxLength(ClaimAuditRecord.MaxSummaryLength).IsRequired();
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasOne<Claim>()
                .WithMany()
                .HasForeignKey(e => e.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.ClaimId, e.OccurredAtUtc })
                .HasDatabaseName("ix_claim_audit_records_claim_occurred");
        });

        modelBuilder.Entity<ClaimOutboxEvent>(entity =>
        {
            entity.ToTable("claim_outbox_events", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ClaimId).IsRequired();
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.EventType).HasMaxLength(ClaimOutboxEvent.MaxEventTypeLength).IsRequired();
            entity.Property(e => e.PayloadJson).HasMaxLength(ClaimOutboxEvent.MaxPayloadLength).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.PublishedAtUtc);
            entity.Property(e => e.AttemptCount).IsRequired();

            entity.HasOne<Claim>()
                .WithMany()
                .HasForeignKey(e => e.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.PublishedAtUtc, e.CreatedAtUtc })
                .HasDatabaseName("ix_claim_outbox_events_unpublished");
        });
    }
}
