using FoodLoop.Modules.Moderation.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Moderation.Persistence;

/// <summary>
/// Entity Framework Core DbContext for the Moderation module (<c>moderation</c> schema).
/// </summary>
public sealed class ModerationDbContext(DbContextOptions<ModerationDbContext> options) : DbContext(options)
{
    public const string Schema = "moderation";

    public DbSet<IssueReport> IssueReports => Set<IssueReport>();
    public DbSet<IssueEvidence> IssueEvidences => Set<IssueEvidence>();
    public DbSet<IssueAuditRecord> IssueAuditRecords => Set<IssueAuditRecord>();
    public DbSet<PlatformPolicySetting> PlatformPolicySettings => Set<PlatformPolicySetting>();
    public DbSet<PolicyAuditRecord> PolicyAuditRecords => Set<PolicyAuditRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<IssueReport>(entity =>
        {
            entity.ToTable("issue_reports");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TargetKind).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.IssueType).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(IssueReport.MaxDescriptionLength).IsRequired();
            entity.Property(e => e.ResolutionReason).HasMaxLength(IssueReport.MaxResolutionReasonLength);
            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken();

            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.IssueType);
            entity.HasIndex(e => e.ReporterAccountId);
            entity.HasIndex(e => e.OfferId);
            entity.HasIndex(e => e.ClaimId);
            entity.HasIndex(e => e.PickupId);
            entity.HasIndex(e => e.TargetOrganizationId);
        });

        modelBuilder.Entity<IssueAuditRecord>(entity =>
        {
            entity.ToTable("issue_audit_records");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Action).HasMaxLength(IssueAuditRecord.MaxActionLength).IsRequired();
            entity.Property(e => e.PreviousStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.NewStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Summary).HasMaxLength(IssueAuditRecord.MaxSummaryLength).IsRequired();
            entity.HasIndex(e => e.IssueReportId);
        });

        modelBuilder.Entity<IssueEvidence>(entity =>
        {
            entity.ToTable("issue_evidences");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ObjectKey).HasMaxLength(IssueEvidence.MaxObjectKeyLength).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(IssueEvidence.MaxContentTypeLength).IsRequired();
            entity.Property(e => e.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.Property(e => e.OriginalFileName).HasMaxLength(IssueEvidence.MaxFileNameLength).IsRequired();
            entity.HasIndex(e => e.IssueReportId);
        });

        modelBuilder.Entity<PlatformPolicySetting>(entity =>
        {
            entity.ToTable("platform_policy_settings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PolicyKey).HasMaxLength(PlatformPolicySetting.MaxKeyLength).IsRequired();
            entity.Property(e => e.Category).HasMaxLength(PlatformPolicySetting.MaxCategoryLength).IsRequired();
            entity.Property(e => e.PolicyValue).HasMaxLength(PlatformPolicySetting.MaxValueLength).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(PlatformPolicySetting.MaxDescriptionLength).IsRequired();
            entity.Property(e => e.ConcurrencyVersion).IsConcurrencyToken();
            entity.HasIndex(e => e.PolicyKey).IsUnique();
        });

        modelBuilder.Entity<PolicyAuditRecord>(entity =>
        {
            entity.ToTable("policy_audit_records");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PolicyKey).HasMaxLength(PlatformPolicySetting.MaxKeyLength).IsRequired();
            entity.Property(e => e.PreviousValue).HasMaxLength(PlatformPolicySetting.MaxValueLength).IsRequired();
            entity.Property(e => e.NewValue).HasMaxLength(PlatformPolicySetting.MaxValueLength).IsRequired();
            entity.Property(e => e.Reason).HasMaxLength(PolicyAuditRecord.MaxReasonLength).IsRequired();
            entity.HasIndex(e => e.PolicyKey);
        });
    }
}
