namespace FoodLoop.SharedKernel.Contracts;

public sealed record PendingExpiryReminder(
    Guid ClaimId,
    Guid OfferId,
    Guid RecipientOrganizationId,
    DateTimeOffset PickupDeadlineUtc);

public sealed record PendingPickupReminder(
    Guid PickupId,
    Guid ClaimId,
    Guid OfferId,
    Guid RecipientOrganizationId,
    Guid? AssignedCollectorAccountId,
    DateTimeOffset ScheduledStartUtc);

public interface IExpiryReminderSource
{
    Task<IReadOnlyList<PendingExpiryReminder>> GetExpiringReservationsAsync(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken);
}

public interface IPickupReminderSource
{
    Task<IReadOnlyList<PendingPickupReminder>> GetUpcomingPickupsAsync(
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken);
}

public interface IOrganizationMemberAccountReader
{
    Task<IReadOnlyList<Guid>> GetActiveMemberAccountIdsAsync(
        Guid organizationId,
        CancellationToken cancellationToken);
}
