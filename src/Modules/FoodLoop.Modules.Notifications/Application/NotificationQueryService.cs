using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Notifications.Application;

public sealed record NotificationItemDto(
    Guid Id,
    NotificationEventType EventType,
    string Title,
    string Body,
    string? ReferenceType,
    Guid? ReferenceId,
    bool IsMandatory,
    bool IsRead,
    DateTimeOffset? ReadAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record PagedNotificationsResponse(
    IReadOnlyList<NotificationItemDto> Items,
    int TotalCount,
    int UnreadCount,
    int Page,
    int PageSize);

public sealed record MarkAllNotificationsReadResponse(int MarkedCount);

public interface INotificationQueryService
{
    Task<Result<PagedNotificationsResponse>> GetInboxAsync(
        Guid actorAccountId,
        bool? unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<NotificationItemDto>> MarkAsReadAsync(
        Guid actorAccountId,
        Guid notificationId,
        CancellationToken cancellationToken);

    Task<Result<MarkAllNotificationsReadResponse>> MarkAllAsReadAsync(
        Guid actorAccountId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Provides recipient-scoped in-app notification inbox queries and read-state transitions.
/// </summary>
public sealed class NotificationQueryService(
    INotificationRepository repository,
    TimeProvider timeProvider) : INotificationQueryService
{
    public async Task<Result<PagedNotificationsResponse>> GetInboxAsync(
        Guid actorAccountId,
        bool? unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (actorAccountId == Guid.Empty)
        {
            return Result.Failure<PagedNotificationsResponse>(
                new Error("notifications.invalid_recipient", "ActorAccountId is required."));
        }

        var normalizedPage = page < 1 ? 1 : page;
        var normalizedPageSize = pageSize is < 1 or > 100 ? 20 : pageSize;

        var (items, totalCount, unreadCount) = await repository.GetPagedForRecipientAsync(
            actorAccountId,
            unreadOnly,
            normalizedPage,
            normalizedPageSize,
            cancellationToken);

        return Result.Success(new PagedNotificationsResponse(
            items.Select(ToDto).ToList(),
            totalCount,
            unreadCount,
            normalizedPage,
            normalizedPageSize));
    }

    public async Task<Result<NotificationItemDto>> MarkAsReadAsync(
        Guid actorAccountId,
        Guid notificationId,
        CancellationToken cancellationToken)
    {
        if (actorAccountId == Guid.Empty || notificationId == Guid.Empty)
        {
            return Result.Failure<NotificationItemDto>(
                new Error("notifications.invalid_identifiers", "ActorAccountId and NotificationId are required."));
        }

        var result = await repository.MarkAsReadAsync(
            actorAccountId,
            notificationId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return result.IsFailure
            ? Result.Failure<NotificationItemDto>(result.Error)
            : Result.Success(ToDto(result.Value));
    }

    public async Task<Result<MarkAllNotificationsReadResponse>> MarkAllAsReadAsync(
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        if (actorAccountId == Guid.Empty)
        {
            return Result.Failure<MarkAllNotificationsReadResponse>(
                new Error("notifications.invalid_recipient", "ActorAccountId is required."));
        }

        var count = await repository.MarkAllAsReadAsync(
            actorAccountId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return Result.Success(new MarkAllNotificationsReadResponse(count));
    }

    private static NotificationItemDto ToDto(NotificationMessage m)
        => new(
            m.Id,
            m.EventType,
            m.Title,
            m.Body,
            m.ReferenceType,
            m.ReferenceId,
            m.IsMandatory,
            m.IsRead,
            m.ReadAtUtc,
            m.CreatedAtUtc);
}
