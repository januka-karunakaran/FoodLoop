using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.SharedKernel;
using Microsoft.AspNetCore.Authorization;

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

        var offers = v1.MapGroup("/offers").RequireAuthorization();

        offers.MapPost("/{offerId:guid}/issues", async (
                Guid offerId,
                ReportOfferIssueRequest request,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.ReportOfferIssueAsync(accountId, offerId, request, cancellationToken);
                return result.IsFailure
                    ? MapModerationError(result.Error)
                    : Results.Created($"/api/v1/issues/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<ReportOfferIssueRequest>>();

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

        issues.MapPost("/{issueId:guid}/evidence", async (
                Guid issueId,
                IFormFile file,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                await using var stream = file.OpenReadStream();
                var result = await reportingService.AttachEvidenceAsync(
                    accountId,
                    issueId,
                    isAdmin,
                    file.FileName,
                    file.ContentType,
                    stream,
                    file.Length,
                    cancellationToken);

                return result.IsFailure
                    ? MapModerationError(result.Error)
                    : Results.Created($"/api/v1/issues/{issueId}/evidence/{result.Value.Id}", result.Value);
            })
            .DisableAntiforgery();

        issues.MapGet("/{issueId:guid}/evidence/{evidenceId:guid}", async (
                Guid issueId,
                Guid evidenceId,
                ClaimsPrincipal user,
                HttpContext httpContext,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole("Administrator");
                var result = await reportingService.GetEvidenceContentAsync(accountId, issueId, evidenceId, isAdmin, cancellationToken);
                if (result.IsFailure)
                {
                    return MapModerationError(result.Error);
                }

                httpContext.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.File(
                    result.Value.ObjectContent.Content,
                    result.Value.ObjectContent.ContentType,
                    fileDownloadName: result.Value.OriginalFileName,
                    enableRangeProcessing: false);
            });

        var adminIssues = v1.MapGroup("/admin/issues")
            .RequireAuthorization(new AuthorizeAttribute { Roles = "Administrator" });

        adminIssues.MapGet("/", async (
                IssueStatus? status,
                IssueType? issueType,
                IssueTargetKind? targetKind,
                int? page,
                int? pageSize,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var filter = new AdminIssueQueueFilter(
                    status,
                    issueType,
                    targetKind,
                    page ?? 1,
                    pageSize ?? 20);
                var result = await reportingService.GetAdminQueueAsync(filter, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            });

        adminIssues.MapGet("/{issueId:guid}", async (
                Guid issueId,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetAdminIssueDetailAsync(issueId, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            });

        adminIssues.MapPost("/{issueId:guid}/transition", async (
                Guid issueId,
                TransitionIssueStatusRequest request,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.TransitionIssueStatusAsync(adminAccountId, issueId, request, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<TransitionIssueStatusRequest>>();

        adminIssues.MapPost("/{issueId:guid}/hide-offer", async (
                Guid issueId,
                HideOfferModerationRequest request,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.HideTargetOfferAsync(adminAccountId, issueId, request, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<HideOfferModerationRequest>>();

        adminIssues.MapPost("/{issueId:guid}/suspend-organization", async (
                Guid issueId,
                SuspendOrganizationModerationRequest request,
                ClaimsPrincipal user,
                IIssueReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.SuspendTargetOrganizationAsync(adminAccountId, issueId, request, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<SuspendOrganizationModerationRequest>>();

        var adminPolicies = v1.MapGroup("/admin/policies")
            .RequireAuthorization(new AuthorizeAttribute { Roles = "Administrator" });

        adminPolicies.MapGet("/", async (
                IPlatformPolicyService policyService,
                CancellationToken cancellationToken)
            => Results.Ok(await policyService.GetEffectivePoliciesAsync(cancellationToken)));

        adminPolicies.MapPut("/{policyKey}", async (
                string policyKey,
                UpdatePlatformPolicyRequest request,
                ClaimsPrincipal user,
                IPlatformPolicyService policyService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await policyService.UpdatePolicyAsync(adminAccountId, policyKey, request, cancellationToken);
                return result.IsFailure ? MapModerationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdatePlatformPolicyRequest>>();

        adminPolicies.MapGet("/{policyKey}/audit", async (
                string policyKey,
                IPlatformPolicyService policyService,
                CancellationToken cancellationToken) =>
            {
                var result = await policyService.GetPolicyAuditAsync(policyKey, cancellationToken);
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
            "pickup.not_found" or "offers.not_found" or "organizations.not_found" or "moderation.not_found" or "moderation.evidence_not_found" or "moderation.unknown_policy_key" => StatusCodes.Status404NotFound,
            "moderation.forbidden" or "moderation.offer_not_visible" => StatusCodes.Status403Forbidden,
            "moderation.invalid_transition"
                or "moderation.duplicate_open_report"
                or "moderation.concurrent_conflict"
                or "organizations.invalid_transition"
                or "offers.already_terminal" => StatusCodes.Status409Conflict,
            "moderation.rate_limit_exceeded" => StatusCodes.Status429TooManyRequests,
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

public sealed class ReportOfferIssueRequestValidator : AbstractValidator<ReportOfferIssueRequest>
{
    public ReportOfferIssueRequestValidator()
    {
        RuleFor(x => x.IssueType).IsInEnum();
        RuleFor(x => x.Description).NotEmpty().MaximumLength(IssueReport.MaxDescriptionLength);
    }
}

public sealed class TransitionIssueStatusRequestValidator : AbstractValidator<TransitionIssueStatusRequest>
{
    public TransitionIssueStatusRequestValidator()
    {
        RuleFor(x => x.TargetStatus).IsInEnum();
        RuleFor(x => x.Reason)
            .MaximumLength(IssueReport.MaxResolutionReasonLength)
            .When(x => x.Reason is not null);
    }
}

public sealed class HideOfferModerationRequestValidator : AbstractValidator<HideOfferModerationRequest>
{
    public HideOfferModerationRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(IssueReport.MaxResolutionReasonLength);
    }
}

public sealed class SuspendOrganizationModerationRequestValidator : AbstractValidator<SuspendOrganizationModerationRequest>
{
    public SuspendOrganizationModerationRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(IssueReport.MaxResolutionReasonLength);
    }
}

public sealed class UpdatePlatformPolicyRequestValidator : AbstractValidator<UpdatePlatformPolicyRequest>
{
    public UpdatePlatformPolicyRequestValidator()
    {
        RuleFor(x => x.Value).NotEmpty().MaximumLength(PlatformPolicySetting.MaxValueLength);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(PolicyAuditRecord.MaxReasonLength);
    }
}
