using FoodLoop.Modules.Safety.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Safety.Persistence;

/// <summary>
/// EF Core DbContext for the Safety module using the dedicated 'safety' PostgreSQL schema.
/// </summary>
public sealed class SafetyDbContext(DbContextOptions<SafetyDbContext> options) : DbContext(options)
{
    public const string Schema = "safety";

    public DbSet<SafetyListingPolicyRule> ListingPolicyRules => Set<SafetyListingPolicyRule>();

    public DbSet<SafetyPolicySettings> PolicySettings => Set<SafetyPolicySettings>();

    public DbSet<OfferTraceLink> OfferTraceLinks => Set<OfferTraceLink>();

    public DbSet<SafetyTraceEvent> SafetyTraceEvents => Set<SafetyTraceEvent>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureTraceEventsAreAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureTraceEventsAreAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureTraceEventsAreAppendOnly()
    {
        var mutated = ChangeTracker.Entries<SafetyTraceEvent>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (mutated)
        {
            throw new InvalidOperationException("Safety trace events are append-only and cannot be modified or deleted.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SafetyListingPolicyRule>(entity =>
        {
            entity.ToTable("safety_listing_policy_rules", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.CategoryCode).HasMaxLength(64).IsRequired();
            entity.Property(e => e.IsPublishingPermitted).IsRequired();
            entity.Property(e => e.BlockedKeywordsCsv).HasMaxLength(1000);
            entity.Property(e => e.RestrictionReason).HasMaxLength(500);
            entity.Property(e => e.UpdatedByAccountId).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();

            entity.HasIndex(e => e.CategoryCode)
                .IsUnique()
                .HasDatabaseName("ix_safety_listing_policy_rules_category_code");
        });

        modelBuilder.Entity<SafetyPolicySettings>(entity =>
        {
            entity.ToTable("safety_policy_settings", Schema);
            entity.HasKey(e => e.Key);

            entity.Property(e => e.Key).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DenyUnconfiguredCategories).IsRequired();
            entity.Property(e => e.UpdatedByAccountId).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<OfferTraceLink>(entity =>
        {
            entity.ToTable("offer_trace_links", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TraceCode).HasMaxLength(OfferTraceLink.MaxTraceCodeLength).IsRequired();
            entity.Property(e => e.OfferId).IsRequired();
            entity.Property(e => e.DonorOrganizationId).IsRequired();
            entity.Property(e => e.DonorBatchReference).HasMaxLength(OfferTraceLink.MaxBatchReferenceLength);
            entity.Property(e => e.ClaimId);
            entity.Property(e => e.CollectionId);
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.ClaimLinkedAtUtc);
            entity.Property(e => e.CollectionLinkedAtUtc);

            entity.HasIndex(e => e.OfferId).IsUnique().HasDatabaseName("ix_offer_trace_links_offer_id");
            entity.HasIndex(e => e.TraceCode).IsUnique().HasDatabaseName("ix_offer_trace_links_trace_code");
        });

        modelBuilder.Entity<SafetyTraceEvent>(entity =>
        {
            entity.ToTable("safety_trace_events", Schema);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TraceLinkId).IsRequired();
            entity.Property(e => e.EventType).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.ActorAccountId);
            entity.Property(e => e.ReferenceId).IsRequired();
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasOne<OfferTraceLink>()
                .WithMany()
                .HasForeignKey(e => e.TraceLinkId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.TraceLinkId, e.OccurredAtUtc })
                .HasDatabaseName("ix_safety_trace_events_link_occurred");
        });
    }
}
