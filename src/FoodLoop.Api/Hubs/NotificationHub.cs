using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FoodLoop.Api.Hubs;

/// <summary>
/// Authenticated SignalR hub for real-time user and organization-scoped notifications.
/// </summary>
[Authorize]
public sealed class NotificationHub(
    IOrganizationMemberAccountReader memberReader) : Hub
{
    public const string HubPath = "/hubs/notifications";
    public const string ReceiveMethod = "NotificationReceived";

    public static string UserGroup(Guid accountId) => $"user:{accountId:N}";
    public static string OrganizationGroup(Guid organizationId) => $"org:{organizationId:N}";

    public override async Task OnConnectedAsync()
    {
        if (TryGetAccountId(Context.User, out var accountId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(accountId), Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }

    public async Task SubscribeOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty)
        {
            throw new HubException("notifications.invalid_organization: OrganizationId is required.");
        }

        if (!TryGetAccountId(Context.User, out var accountId))
        {
            throw new HubException("notifications.unauthorized: Authenticated account is required.");
        }

        var activeMembers = await memberReader.GetActiveMemberAccountIdsAsync(organizationId, Context.ConnectionAborted);
        if (!activeMembers.Contains(accountId))
        {
            throw new HubException("notifications.forbidden: Only active organization members can subscribe to organization notifications.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, OrganizationGroup(organizationId), Context.ConnectionAborted);
    }

    public async Task UnsubscribeOrganization(Guid organizationId)
    {
        if (organizationId != Guid.Empty)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, OrganizationGroup(organizationId), Context.ConnectionAborted);
        }
    }

    private static bool TryGetAccountId(ClaimsPrincipal? user, out Guid accountId)
    {
        accountId = Guid.Empty;
        var raw = user?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }
}
