using FoodLoop.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Notifications.Persistence;

/// <summary>
/// Entity Framework Core DbContext for the Notifications module (<c>notifications</c> schema).
/// </summary>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<NotificationMessage> NotificationMessages => Set<NotificationMessage>();
    public DbSet<NotificationOutboxEvent> NotificationOutboxEvents => Set<NotificationOutboxEvent>();
    public DbSet<NotificationDeliveryLog> NotificationDeliveryLogs => Set<NotificationDeliveryLog>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<NotificationMessage>(entity =>
        {
            entity.ToTable("notification_messages");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(NotificationMessage.MaxTitleLength).IsRequired();
            entity.Property(e => e.Body).HasMaxLength(NotificationMessage.MaxBodyLength).IsRequired();
            entity.Property(e => e.ReferenceType).HasMaxLength(NotificationMessage.MaxReferenceTypeLength);
            entity.Property(e => e.DeduplicationKey).HasMaxLength(NotificationMessage.MaxDeduplicationKeyLength);

            entity.HasIndex(e => new { e.RecipientAccountId, e.IsRead, e.CreatedAtUtc });
            entity.HasIndex(e => new { e.RecipientAccountId, e.DeduplicationKey })
                .IsUnique()
                .HasFilter("\"DeduplicationKey\" IS NOT NULL");
        });

        modelBuilder.Entity<NotificationOutboxEvent>(entity =>
        {
            entity.ToTable("notification_outbox_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasConversion<string>().HasMaxLength(64).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.PayloadJson).IsRequired();
            entity.Property(e => e.DeduplicationKey).HasMaxLength(NotificationMessage.MaxDeduplicationKeyLength);
            entity.Property(e => e.LastError).HasMaxLength(NotificationOutboxEvent.MaxErrorLength);

            entity.HasIndex(e => new { e.Status, e.NextAttemptAtUtc });
            entity.HasIndex(e => e.DeduplicationKey)
                .IsUnique()
                .HasFilter("\"DeduplicationKey\" IS NOT NULL");
        });

        modelBuilder.Entity<NotificationDeliveryLog>(entity =>
        {
            entity.ToTable("notification_delivery_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Channel).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.ErrorSummary).HasMaxLength(NotificationDeliveryLog.MaxErrorSummaryLength);

            entity.HasIndex(e => e.OutboxEventId);
            entity.HasIndex(e => new { e.OutboxEventId, e.RecipientAccountId, e.Channel })
                .IsUnique()
                .HasFilter("\"Status\" = 'Succeeded'");
        });

        modelBuilder.Entity<NotificationPreference>(entity =>
        {
            entity.ToTable("notification_preferences");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SavedCategoryFilter).HasMaxLength(NotificationPreference.MaxCategoryFilterLength);
            entity.HasIndex(e => e.AccountId).IsUnique();
        });
    }
}
