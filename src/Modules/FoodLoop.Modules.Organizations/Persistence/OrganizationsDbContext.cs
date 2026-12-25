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

    public DbSet<OrganizationMembership> Memberships => Set<OrganizationMembership>();

    public DbSet<VerificationEvidence> VerificationEvidences => Set<VerificationEvidence>();

    public DbSet<OrganizationInvitation> Invitations => Set<OrganizationInvitation>();

    public DbSet<OrganizationAuditEvent> AuditEvents => Set<OrganizationAuditEvent>();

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
            entity.Property(e => e.IsFlagged).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.FlagReason).HasMaxLength(1000);
            entity.Property(e => e.FlaggedAtUtc);
            entity.Property(e => e.AddressLine1).HasMaxLength(200);
            entity.Property(e => e.City).HasMaxLength(100);
            entity.Property(e => e.District).HasMaxLength(100);
            entity.Property(e => e.PostalCode).HasMaxLength(20);
            entity.Property(e => e.ContactPhone).HasMaxLength(40);
            entity.Property(e => e.ContactEmail).HasMaxLength(320);
            entity.Property(e => e.ServiceAreaDescription).HasMaxLength(500);
            entity.Property(e => e.Latitude);
            entity.Property(e => e.Longitude);
            entity.Property(e => e.CreatedByAccountId).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();
            entity.Property(e => e.SubmittedAtUtc);
            entity.Property(e => e.VerifiedAtUtc);
            entity.Property(e => e.SuspendedAtUtc);

            entity.Ignore(e => e.IsEligibleForMarketplace);
            entity.Ignore(e => e.HasCompleteProfileMetadata);

            entity.HasIndex(e => e.NormalizedName)
                .IsUnique()
                .HasDatabaseName("ix_organizations_normalized_name");

            entity.HasIndex(e => new { e.Type, e.VerificationStatus })
                .HasDatabaseName("ix_organizations_type_verification_status");
        });

        modelBuilder.Entity<OrganizationMembership>(entity =>
        {
            entity.ToTable("organization_memberships", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.OrganizationId).IsRequired();
            entity.Property(e => e.AccountId).IsRequired();

            entity.Property(e => e.Role)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(e => e.Status)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(e => e.GrantedByAccountId).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.RevokedAtUtc);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.OrganizationId, e.AccountId })
                .IsUnique()
                .HasDatabaseName("ix_organization_memberships_org_account");

            entity.HasIndex(e => e.AccountId)
                .HasDatabaseName("ix_organization_memberships_account_id");
        });

        modelBuilder.Entity<VerificationEvidence>(entity =>
        {
            entity.ToTable("verification_evidences", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.OrganizationId).IsRequired();
            entity.Property(e => e.UploadedByAccountId).IsRequired();
            entity.Property(e => e.OriginalFileName).HasMaxLength(VerificationEvidence.MaxFileNameLength).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(e => e.FileSizeBytes).IsRequired();
            entity.Property(e => e.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.Property(e => e.StorageKey).HasMaxLength(300).IsRequired();
            entity.Property(e => e.UploadedAtUtc).IsRequired();

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.OrganizationId)
                .HasDatabaseName("ix_verification_evidences_organization_id");
        });

        modelBuilder.Entity<OrganizationInvitation>(entity =>
        {
            entity.ToTable("organization_invitations", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.OrganizationId).IsRequired();
            entity.Property(e => e.InvitedEmail).HasMaxLength(320).IsRequired();
            entity.Property(e => e.NormalizedInvitedEmail).HasMaxLength(320).IsRequired();
            entity.Property(e => e.Role)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired();
            entity.Property(e => e.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(e => e.InvitedByAccountId).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.Property(e => e.AcceptedAtUtc);
            entity.Property(e => e.AcceptedByAccountId);
            entity.Property(e => e.RevokedAtUtc);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.TokenHash)
                .IsUnique()
                .HasDatabaseName("ix_organization_invitations_token_hash");

            entity.HasIndex(e => new { e.OrganizationId, e.NormalizedInvitedEmail })
                .HasDatabaseName("ix_organization_invitations_org_email");
        });

        modelBuilder.Entity<OrganizationAuditEvent>(entity =>
        {
            entity.ToTable("organization_audit_events", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.OrganizationId).IsRequired();
            entity.Property(e => e.EventType)
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();
            entity.Property(e => e.ActorAccountId);
            entity.Property(e => e.Summary).HasMaxLength(OrganizationAuditEvent.MaxSummaryLength).IsRequired();
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(e => e.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.OrganizationId, e.OccurredAtUtc })
                .HasDatabaseName("ix_organization_audit_events_org_occurred");
        });
    }
}
