using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Notifications.Application;
using FoodLoop.Modules.Notifications.Domain;
using FoodLoop.SharedKernel;
using Microsoft.AspNetCore.Authorization;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Minimal API endpoints for recipient-scoped in-app notifications.
/// </summary>
public static class NotificationsEndpoints
{
    public static RouteGroupBuilder MapNotificationsEndpoints(this RouteGroupBuilder v1)
    {
        var notifications = v1.MapGroup("/notifications").RequireAuthorization();

        notifications.MapGet("/", async (
                bool? unreadOnly,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                INotificationQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await queryService.GetInboxAsync(
                    accountId,
                    unreadOnly,
                    page ?? 1,
                    pageSize ?? 20,
                    cancellationToken);

                return result.IsFailure ? MapNotificationError(result.Error) : Results.Ok(result.Value);
            });

        notifications.MapPost("/{notificationId:guid}/read", async (
                Guid notificationId,
                ClaimsPrincipal user,
                INotificationQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await queryService.MarkAsReadAsync(accountId, notificationId, cancellationToken);
                return result.IsFailure ? MapNotificationError(result.Error) : Results.Ok(result.Value);
            });

        notifications.MapPost("/read-all", async (
                ClaimsPrincipal user,
                INotificationQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await queryService.MarkAllAsReadAsync(accountId, cancellationToken);
                return result.IsFailure ? MapNotificationError(result.Error) : Results.Ok(result.Value);
            });

        notifications.MapGet("/preferences", async (
                ClaimsPrincipal user,
                INotificationPreferenceService preferenceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await preferenceService.GetMyPreferencesAsync(accountId, cancellationToken);
                return result.IsFailure ? MapNotificationError(result.Error) : Results.Ok(result.Value);
            });

        notifications.MapPut("/preferences", async (
                UpdateNotificationPreferencesRequest request,
                ClaimsPrincipal user,
                INotificationPreferenceService preferenceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await preferenceService.UpdateMyPreferencesAsync(accountId, request, cancellationToken);
                return result.IsFailure ? MapNotificationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdateNotificationPreferencesRequest>>();

        var adminNotifications = v1.MapGroup("/admin/notifications")
            .RequireAuthorization(new AuthorizeAttribute { Roles = "Administrator" });

        adminNotifications.MapGet("/metrics", async (
                INotificationObservabilityService observabilityService,
                CancellationToken cancellationToken)
            => Results.Ok(await observabilityService.GetDeliveryMetricsAsync(cancellationToken)));

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapNotificationError(Error error)
    {
        var statusCode = error.Code switch
        {
            "notifications.not_found" => StatusCodes.Status404NotFound,
            "notifications.forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}

public sealed class UpdateNotificationPreferencesRequestValidator : AbstractValidator<UpdateNotificationPreferencesRequest>
{
    public UpdateNotificationPreferencesRequestValidator()
    {
        RuleFor(x => x.SavedCategoryFilter)
            .MaximumLength(NotificationPreference.MaxCategoryFilterLength)
            .When(x => x.SavedCategoryFilter is not null);
        RuleFor(x => x.SavedRadiusKm)
            .GreaterThan(0d)
            .LessThanOrEqualTo(NotificationPreference.MaxRadiusKm)
            .When(x => x.SavedRadiusKm.HasValue);
    }
}
