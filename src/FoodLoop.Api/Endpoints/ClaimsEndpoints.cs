using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.SharedKernel;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Claims module endpoints onto the versioned API route group.
/// </summary>
public static class ClaimsEndpoints
{
    public static RouteGroupBuilder MapClaimsEndpoints(this RouteGroupBuilder v1)
    {
        var claims = v1.MapGroup("/claims")
            .RequireAuthorization();

        claims.MapPost("/", async (
                CreateClaimRequest request,
                ClaimsPrincipal user,
                HttpContext httpContext,
                IClaimService claimService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
                var result = await claimService.CreateClaimAsync(accountId, request, cancellationToken, idempotencyKey);
                if (result.IsFailure)
                {
                    return MapClaimError(result.Error);
                }

                if (result.Value.IsIdempotentReplay)
                {
                    httpContext.Response.Headers["X-Idempotency-Replay"] = "true";
                    return Results.Ok(result.Value);
                }

                return Results.Created($"/api/v1/claims/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CreateClaimRequest>>();

        claims.MapGet("/recipient/{recipientOrganizationId:guid}", async (
                Guid recipientOrganizationId,
                ClaimStatus? status,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                IClaimQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await queryService.ListRecipientClaimsAsync(
                    accountId,
                    recipientOrganizationId,
                    status,
                    page ?? 1,
                    pageSize ?? ClaimQueryService.DefaultPageSize,
                    cancellationToken);

                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            });

        claims.MapGet("/donor/{donorOrganizationId:guid}", async (
                Guid donorOrganizationId,
                Guid? offerId,
                ClaimStatus? status,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                IClaimQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await queryService.ListDonorClaimsAsync(
                    accountId,
                    donorOrganizationId,
                    offerId,
                    status,
                    page ?? 1,
                    pageSize ?? ClaimQueryService.DefaultPageSize,
                    cancellationToken);

                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            });

        claims.MapGet("/{claimId:guid}", async (
                Guid claimId,
                ClaimsPrincipal user,
                IClaimQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                var result = await queryService.GetClaimByIdAsync(accountId, claimId, isAdmin, cancellationToken);
                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            });

        claims.MapGet("/{claimId:guid}/pickup-details", async (
                Guid claimId,
                ClaimsPrincipal user,
                IClaimQueryService queryService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                var result = await queryService.GetPrivatePickupDetailsAsync(accountId, claimId, isAdmin, cancellationToken);
                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            });

        claims.MapPost("/{claimId:guid}/approve", async (
                Guid claimId,
                ApproveClaimRequest? request,
                ClaimsPrincipal user,
                IClaimDecisionService decisionService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await decisionService.ApproveClaimAsync(
                    accountId,
                    claimId,
                    cancellationToken,
                    request?.ApprovedQuantity);
                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            });

        claims.MapPost("/{claimId:guid}/reject", async (
                Guid claimId,
                RejectClaimRequest request,
                ClaimsPrincipal user,
                IClaimDecisionService decisionService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await decisionService.RejectClaimAsync(accountId, claimId, request.Reason, cancellationToken);
                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<RejectClaimRequest>>();

        claims.MapPost("/{claimId:guid}/cancel", async (
                Guid claimId,
                CancelClaimRequest request,
                ClaimsPrincipal user,
                IClaimDecisionService decisionService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await decisionService.CancelClaimAsync(accountId, claimId, request.Reason, cancellationToken);
                return result.IsFailure ? MapClaimError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CancelClaimRequest>>();

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapClaimError(Error error)
    {
        var statusCode = error.Code switch
        {
            "offers.not_found" or "claims.organization_not_found" or "claims.not_found" => StatusCodes.Status404NotFound,
            "claims.forbidden"
                or "claims.recipient_not_verified_or_suspended"
                or "claims.pickup_details_not_authorized"
                or "claims.pickup_details_expired" => StatusCodes.Status403Forbidden,
            "claims.insufficient_inventory"
                or "claims.offer_not_claimable"
                or "claims.offer_expired"
                or "claims.exceeds_recipient_capacity"
                or "claims.unit_mismatch"
                or "claims.idempotency_conflict"
                or "claims.stale_offer_quantity"
                or "claims.concurrent_conflict"
                or "claims.invalid_transition"
                or "claims.reservation_not_active"
                or "claims.partial_approval_disabled"
                or "claims.approved_quantity_exceeds_claimed" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}

/// <summary>
/// FluentValidation rules for <see cref="CreateClaimRequest"/>.
/// </summary>
public sealed class CreateClaimRequestValidator : AbstractValidator<CreateClaimRequest>
{
    public CreateClaimRequestValidator()
    {
        RuleFor(x => x.OfferId).NotEmpty();
        RuleFor(x => x.RecipientOrganizationId).NotEmpty();
        RuleFor(x => x.Quantity)
            .GreaterThan(0m)
            .Must(q => decimal.Round(q, FoodLoop.Modules.Claims.Domain.Claim.QuantityScale) == q)
            .WithMessage($"Quantity cannot have more than {FoodLoop.Modules.Claims.Domain.Claim.QuantityScale} decimal places.");
        RuleFor(x => x.RecipientCapacityUnits)
            .GreaterThan(0m)
            .When(x => x.RecipientCapacityUnits.HasValue);
        RuleFor(x => x.ExpectedConcurrencyVersion)
            .GreaterThan(0)
            .When(x => x.ExpectedConcurrencyVersion.HasValue);
    }
}

/// <summary>
/// FluentValidation rules for <see cref="RejectClaimRequest"/>.
/// </summary>
public sealed class RejectClaimRequestValidator : AbstractValidator<RejectClaimRequest>
{
    public RejectClaimRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(FoodLoop.Modules.Claims.Domain.Claim.MaxCancellationReasonLength);
    }
}

/// <summary>
/// FluentValidation rules for <see cref="CancelClaimRequest"/>.
/// </summary>
public sealed class CancelClaimRequestValidator : AbstractValidator<CancelClaimRequest>
{
    public CancelClaimRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(FoodLoop.Modules.Claims.Domain.Claim.MaxCancellationReasonLength);
    }
}
