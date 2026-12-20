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
    }
}
