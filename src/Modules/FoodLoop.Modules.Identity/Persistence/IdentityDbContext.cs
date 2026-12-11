using FoodLoop.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Identity.Persistence;

/// <summary>
/// EF Core DbContext for the Identity module using the dedicated 'identity' PostgreSQL schema.
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public const string Schema = "identity";

    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();

    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();

    public DbSet<RefreshTokenSession> RefreshTokenSessions => Set<RefreshTokenSession>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    public DbSet<AuthAuditEvent> AuthAuditEvents => Set<AuthAuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("user_accounts", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Email).HasMaxLength(320).IsRequired();
            entity.Property(e => e.NormalizedEmail).HasMaxLength(320).IsRequired();
            entity.Property(e => e.FullName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.PasswordHash).HasMaxLength(512).IsRequired();

            entity.Property(e => e.Role)
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();

            entity.Property(e => e.Status)
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();

            entity.Property(e => e.AccessFailedCount).IsRequired();
            entity.Property(e => e.LockoutEndUtc);
            entity.Property(e => e.EmailVerifiedAtUtc);
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).IsRequired();

            entity.HasIndex(e => e.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName("ix_user_accounts_normalized_email");
        });

        modelBuilder.Entity<EmailVerificationToken>(entity =>
        {
            entity.ToTable("email_verification_tokens", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.UserAccountId).IsRequired();
            entity.Property(e => e.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.Property(e => e.ConsumedAtUtc);
            entity.Property(e => e.CreatedAtUtc).IsRequired();

            entity.HasIndex(e => e.TokenHash)
                .IsUnique()
                .HasDatabaseName("ix_email_verification_tokens_token_hash");

            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(e => e.UserAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshTokenSession>(entity =>
        {
            entity.ToTable("refresh_token_sessions", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FamilyId).IsRequired();
            entity.Property(e => e.UserAccountId).IsRequired();
            entity.Property(e => e.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.Property(e => e.CreatedAtUtc).IsRequired();
            entity.Property(e => e.UsedAtUtc);
            entity.Property(e => e.RevokedAtUtc);
            entity.Property(e => e.RevocationReason).HasMaxLength(256);
            entity.Property(e => e.ReplacedByTokenId);

            entity.HasIndex(e => e.TokenHash)
                .IsUnique()
                .HasDatabaseName("ix_refresh_token_sessions_token_hash");

            entity.HasIndex(e => e.FamilyId)
                .HasDatabaseName("ix_refresh_token_sessions_family_id");

            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(e => e.UserAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.ToTable("password_reset_tokens", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.UserAccountId).IsRequired();
            entity.Property(e => e.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).IsRequired();
            entity.Property(e => e.ConsumedAtUtc);
            entity.Property(e => e.CreatedAtUtc).IsRequired();

            entity.HasIndex(e => e.TokenHash)
                .IsUnique()
                .HasDatabaseName("ix_password_reset_tokens_token_hash");

            entity.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(e => e.UserAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuthAuditEvent>(entity =>
        {
            entity.ToTable("auth_audit_events", Schema);
            entity.HasKey(e => e.Id);

            entity.Property(e => e.EventType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.UserAccountId);
            entity.Property(e => e.EmailMasked).HasMaxLength(320);
            entity.Property(e => e.Outcome).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DetailCode).HasMaxLength(128);
            entity.Property(e => e.OccurredAtUtc).IsRequired();

            entity.HasIndex(e => e.OccurredAtUtc)
                .HasDatabaseName("ix_auth_audit_events_occurred_at_utc");

            entity.HasIndex(e => e.UserAccountId)
                .HasDatabaseName("ix_auth_audit_events_user_account_id");
        });
    }
}
