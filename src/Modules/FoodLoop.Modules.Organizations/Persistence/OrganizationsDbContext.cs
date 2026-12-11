using FoodLoop.Modules.Organizations.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Persistence;

/// <summary>
/// EF Core DbContext for the Organizations module using the dedicated 'organizations' PostgreSQL schema.
/// </summary>
public sealed class OrganizationsDbContext(DbContextOptions<OrganizationsDbContext> options) : DbContext(options)
{
    public const string Schema = "organizations";

    public DbSet<Organization> Organizations => Set<Organization>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Organization>(entity =>
        {
            entity.ToTable("organizations", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Name).HasMaxLength(Organization.MaxNameLength).IsRequired();
            entity.Property(e => e.NormalizedName).HasMaxLength(Organization.MaxNameLength).IsRequired();
            entity.Property(e => e.RegistrationNumber).HasMaxLength(Organization.MaxRegistrationNumberLength);

            entity.Property(e => e.Type)
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();

            entity.Property(e => e.VerificationStatus)
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();

            entity.Property(e => e.VerificationNotes).HasMaxLength(2000);
            entity.Property(e => e.SuspensionReason).HasMaxLength(1000);
            entity.Property(e => e.CreatedByAccountId).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();
            entity.Property(e => e.SubmittedAtUtc);
            entity.Property(e => e.VerifiedAtUtc);
            entity.Property(e => e.SuspendedAtUtc);

            entity.Ignore(e => e.IsEligibleForMarketplace);

            entity.HasIndex(e => e.NormalizedName)
                .IsUnique()
                .HasDatabaseName("ix_organizations_normalized_name");

            entity.HasIndex(e => new { e.Type, e.VerificationStatus })
                .HasDatabaseName("ix_organizations_type_verification_status");
        });
    }
}
