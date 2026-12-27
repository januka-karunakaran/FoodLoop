using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace FoodLoop.Api.Hubs;

/// <summary>
/// Dispatches real-time notification messages over SignalR to scoped user and organization groups.
/// </summary>
public sealed class SignalRNotificationPusher(
    IHubContext<NotificationHub> hubContext) : INotificationRealtimePusher
{
    public Task PushToUserAsync(
        Guid recipientAccountId,
        NotificationRealtimeMessage message,
        CancellationToken cancellationToken = default)
        => hubContext.Clients
            .Group(NotificationHub.UserGroup(recipientAccountId))
            .SendAsync(NotificationHub.ReceiveMethod, message, cancellationToken);

    public Task PushToOrganizationAsync(
        Guid organizationId,
        NotificationRealtimeMessage message,
        CancellationToken cancellationToken = default)
        => hubContext.Clients
            .Group(NotificationHub.OrganizationGroup(organizationId))
            .SendAsync(NotificationHub.ReceiveMethod, message, cancellationToken);
}
