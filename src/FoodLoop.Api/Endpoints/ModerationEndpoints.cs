using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.SharedKernel;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Minimal API endpoints for reporting handover/offer issues and moderation workflows.
/// </summary>
public static class ModerationEndpoints
{
    public static RouteGroupBuilder MapModerationEndpoints(this RouteGroupBuilder v1)
    {
        var pickups = v1.MapGroup("/pickups").RequireAuthorization();

        pickups.MapPost("/{pickupId:guid}/issues", async (
                Guid pickupId,
                ReportHandoverIssueRequest request,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.ReportHandoverIssueAsync(accountId, pickupId, request, cancellationToken);
                return result.IsFailure
                    ? MapModerationError(result.Error)
                    : Results.Created($"/api/v1/issues/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<ReportHandoverIssueRequest>>();

        var issues = v1.MapGroup("/issues").RequireAuthorization();

        issues.MapGet("/{issueId:guid}", async (
                Guid issueId,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                var result = await reportingService.GetIssueByIdAsync(accountId, issueId, isAdmin, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            });

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapModerationError(Error error)
    {
        var statusCode = error.Code switch
        {
            "pickup.not_found" or "moderation.not_found" => StatusCodes.Status404NotFound,
            "moderation.forbidden" => StatusCodes.Status403Forbidden,
            "moderation.invalid_transition" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}

public sealed class ReportHandoverIssueRequestValidator : AbstractValidator<ReportHandoverIssueRequest>
{
    public ReportHandoverIssueRequestValidator()
    {
        RuleFor(x => x.IssueType).IsInEnum();
        RuleFor(x => x.Description).NotEmpty().MaximumLength(IssueReport.MaxDescriptionLength);
    }
}
