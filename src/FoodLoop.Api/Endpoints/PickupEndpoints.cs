using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Pickup.Application;
using FoodLoop.SharedKernel;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Pickup module endpoints onto the versioned API route group.
/// </summary>
public static class PickupEndpoints
{
    public static RouteGroupBuilder MapPickupEndpoints(this RouteGroupBuilder v1)
    {
        var pickups = v1.MapGroup("/pickups")
            .RequireAuthorization();

        pickups.MapPost("/", async (
                InitializePickupRequest request,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.InitializePickupAsync(accountId, request, cancellationToken);
                return result.IsFailure
                    ? MapPickupError(result.Error)
                    : Results.Created($"/api/v1/pickups/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<InitializePickupRequest>>();

        pickups.MapGet("/{pickupId:guid}", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                var result = await pickupService.GetPickupByIdAsync(accountId, pickupId, isAdmin, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPut("/{pickupId:guid}/window", async (
                Guid pickupId,
                ReschedulePickupWindowRequest request,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.ReschedulePickupWindowAsync(accountId, pickupId, request, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<ReschedulePickupWindowRequest>>();

        pickups.MapPost("/{pickupId:guid}/assign-collector", async (
                Guid pickupId,
                AssignCollectorRequest request,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.AssignCollectorAsync(accountId, pickupId, request, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<AssignCollectorRequest>>();

        pickups.MapPost("/{pickupId:guid}/en-route", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.MarkEnRouteAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPost("/{pickupId:guid}/arrived", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.MarkArrivedAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPost("/{pickupId:guid}/code", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.IssuePickupCodeAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPost("/{pickupId:guid}/verify-code", async (
                Guid pickupId,
                VerifyPickupCodeRequest request,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.VerifyPickupCodeAsync(accountId, pickupId, request, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<VerifyPickupCodeRequest>>();

        pickups.MapPost("/{pickupId:guid}/confirm-donor", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.ConfirmDonorHandoverAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPost("/{pickupId:guid}/confirm-recipient", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.ConfirmRecipientHandoverAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        pickups.MapPut("/{pickupId:guid}/collected-quantity", async (
                Guid pickupId,
                RecordCollectedQuantityRequest request,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.RecordCollectedQuantityAsync(accountId, pickupId, request, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<RecordCollectedQuantityRequest>>();

        pickups.MapPost("/{pickupId:guid}/complete", async (
                Guid pickupId,
                ClaimsPrincipal user,
                IPickupService pickupService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await pickupService.CompleteHandoverAsync(accountId, pickupId, cancellationToken);
                return result.IsFailure ? MapPickupError(result.Error) : Results.Ok(result.Value);
            });

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapPickupError(Error error)
    {
        var statusCode = error.Code switch
        {
            "claims.not_found" or "pickup.not_found" => StatusCodes.Status404NotFound,
            "pickup.forbidden" or "pickup.invalid_collector" => StatusCodes.Status403Forbidden,
            "pickup.claim_not_accepted"
                or "pickup.claim_expired"
                or "pickup.already_exists"
                or "pickup.invalid_window"
                or "pickup.reschedule_not_allowed"
                or "pickup.invalid_transition"
                or "pickup.code_not_issued"
                or "pickup.code_expired"
                or "pickup.invalid_code"
                or "pickup.invalid_code_hash"
                or "pickup.already_confirmed"
                or "pickup.over_collection"
                or "pickup.dual_confirmation_required"
                or "claims.invalid_transition"
                or "pickup.concurrent_conflict" => StatusCodes.Status409Conflict,
            "pickup.code_locked" => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}

public sealed class InitializePickupRequestValidator : AbstractValidator<InitializePickupRequest>
{
    public InitializePickupRequestValidator()
    {
        RuleFor(x => x.ClaimId).NotEmpty();
    }
}

public sealed class ReschedulePickupWindowRequestValidator : AbstractValidator<ReschedulePickupWindowRequest>
{
    public ReschedulePickupWindowRequestValidator()
    {
        RuleFor(x => x.ScheduledEndUtc)
            .GreaterThan(x => x.ScheduledStartUtc)
            .WithMessage("ScheduledEndUtc must be after ScheduledStartUtc.");
    }
}

public sealed class AssignCollectorRequestValidator : AbstractValidator<AssignCollectorRequest>
{
    public AssignCollectorRequestValidator()
    {
        RuleFor(x => x.CollectorAccountId).NotEmpty();
    }
}

public sealed class VerifyPickupCodeRequestValidator : AbstractValidator<VerifyPickupCodeRequest>
{
    public VerifyPickupCodeRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32);
    }
}

public sealed class RecordCollectedQuantityRequestValidator : AbstractValidator<RecordCollectedQuantityRequest>
{
    public RecordCollectedQuantityRequestValidator()
    {
        RuleFor(x => x.ActualCollectedQuantity).GreaterThan(0m);
        RuleFor(x => x.PartialCollectionReason)
            .MaximumLength(FoodLoop.Modules.Pickup.Domain.PickupCollection.MaxReasonLength)
            .When(x => x.PartialCollectionReason is not null);
    }
}
