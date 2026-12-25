using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record ReminderRunSummary(
    int ExpiryRemindersSent,
    int PickupRemindersSent,
    int DuplicatesSuppressed);

public interface INotificationReminderService
{
    Task<ReminderRunSummary> SendDueRemindersAsync(
        int expiryLeadMinutes = 30,
        int pickupLeadMinutes = 30,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Schedules deterministic expiry and pickup reminder notifications with duplicate suppression.
/// </summary>
public sealed class NotificationReminderService(
    INotificationRepository repository,
    INotificationEventPublisher publisher,
    TimeProvider timeProvider,
    IExpiryReminderSource? expirySource = null,
    IPickupReminderSource? pickupSource = null,
    IOrganizationMemberAccountReader? memberReader = null) : INotificationReminderService
{
    public async Task<ReminderRunSummary> SendDueRemindersAsync(
        int expiryLeadMinutes = 30,
        int pickupLeadMinutes = 30,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var expirySent = 0;
        var pickupSent = 0;
        var suppressed = 0;

        if (expirySource is not null && memberReader is not null)
        {
            var expiring = await expirySource.GetExpiringReservationsAsync(
                now,
                now.AddMinutes(Math.Max(1, expiryLeadMinutes)),
                cancellationToken);

            foreach (var item in expiring)
            {
                var dedupKey = $"reminder:expiry:{item.ClaimId:N}";
                if (await repository.ExistsOutboxByDeduplicationKeyAsync(dedupKey, cancellationToken))
                {
                    suppressed++;
                    continue;
                }

                var recipients = await memberReader.GetActiveMemberAccountIdsAsync(item.RecipientOrganizationId, cancellationToken);
                if (recipients.Count == 0)
                {
                    continue;
                }

                var res = await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.ReservationExpiringSoon,
                    recipients,
                    "Reservation expiring soon",
                    $"Claim reservation expires at {item.PickupDeadlineUtc:O}. Complete pickup before expiry.",
                    "Claim",
                    item.ClaimId,
                    IsMandatory: true,
                    DeduplicationKey: dedupKey), cancellationToken);

                if (res.IsSuccess)
                {
                    expirySent++;
                }
            }
        }

        if (pickupSource is not null)
        {
            var upcoming = await pickupSource.GetUpcomingPickupsAsync(
                now,
                now.AddMinutes(Math.Max(1, pickupLeadMinutes)),
                cancellationToken);

            foreach (var item in upcoming)
            {
                var dedupKey = $"reminder:pickup:{item.PickupId:N}";
                if (await repository.ExistsOutboxByDeduplicationKeyAsync(dedupKey, cancellationToken))
                {
                    suppressed++;
                    continue;
                }

                IReadOnlyList<Guid> recipients = item.AssignedCollectorAccountId.HasValue
                    ? [item.AssignedCollectorAccountId.Value]
                    : memberReader is not null
                        ? await memberReader.GetActiveMemberAccountIdsAsync(item.RecipientOrganizationId, cancellationToken)
                        : [];

                if (recipients.Count == 0)
                {
                    continue;
                }

                var res = await publisher.PublishAsync(new NotificationEventPayload(
                    NotificationEventType.PickupScheduled,
                    recipients,
                    "Upcoming pickup reminder",
                    $"Scheduled pickup starts at {item.ScheduledStartUtc:O}.",
                    "Pickup",
                    item.PickupId,
                    IsMandatory: false,
                    DeduplicationKey: dedupKey), cancellationToken);

                if (res.IsSuccess)
                {
                    pickupSent++;
                }
            }
        }

        return new ReminderRunSummary(expirySent, pickupSent, suppressed);
    }
}
