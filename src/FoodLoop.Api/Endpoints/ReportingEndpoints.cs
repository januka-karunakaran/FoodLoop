using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FoodLoop.Modules.Reporting.Application;
using FoodLoop.SharedKernel;
using Microsoft.AspNetCore.Authorization;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Minimal API endpoints for scoped donation history, impact reporting, and audit queries.
/// </summary>
public static class ReportingEndpoints
{
    public static RouteGroupBuilder MapReportingEndpoints(this RouteGroupBuilder v1)
    {
        var reports = v1.MapGroup("/reports").RequireAuthorization();

        reports.MapGet("/organizations/{organizationId:guid}/donor-history", async (
                Guid organizationId,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorHistoryAsync(
                    organizationId,
                    accountId,
                    page ?? 1,
                    pageSize ?? 20,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/recipient-history", async (
                Guid organizationId,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetRecipientHistoryAsync(
                    organizationId,
                    accountId,
                    page ?? 1,
                    pageSize ?? 20,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/quantity-metrics", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorQuantityMetricsAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/admin/quantity-metrics", [Authorize(Roles = "Administrator")] async (
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetPlatformQuantityMetricsAsync(
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/donor-impact", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorImpactSummaryAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/recipient-impact", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetRecipientImpactSummaryAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/admin/impact-summary", [Authorize(Roles = "Administrator")] async (
                Guid? organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetPlatformImpactSummaryAsync(
                    organizationId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/donor-impact/estimates", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorImpactEstimatesAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/recipient-impact/estimates", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetRecipientImpactEstimatesAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/admin/impact-summary/estimates", [Authorize(Roles = "Administrator")] async (
                Guid? organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetPlatformImpactEstimatesAsync(
                    organizationId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/donor-timeliness", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorTimelinessMetricsAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/admin/timeliness-metrics", [Authorize(Roles = "Administrator")] async (
                Guid? organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetPlatformTimelinessMetricsAsync(
                    organizationId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/organizations/{organizationId:guid}/donor-reliability", async (
                Guid organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                ClaimsPrincipal user,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await reportingService.GetDonorReliabilityMetricsAsync(
                    organizationId,
                    accountId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        reports.MapGet("/admin/reliability-metrics", [Authorize(Roles = "Administrator")] async (
                Guid? organizationId,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                IReportingService reportingService,
                CancellationToken cancellationToken) =>
            {
                var result = await reportingService.GetPlatformReliabilityMetricsAsync(
                    organizationId,
                    fromUtc,
                    toUtc,
                    cancellationToken);

                return result.IsFailure ? MapReportingError(result.Error) : Results.Ok(result.Value);
            });

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out accountId);
    }

    private static IResult MapReportingError(Error error) =>
        error.Code switch
        {
            "Reporting.InvalidPage" or "Reporting.InvalidPageSize" or "Reporting.InvalidDateRange" or "Reporting.InvalidEstimateMethodology" => Results.BadRequest(new { error.Code, error.Message }),
            "Reporting.OrganizationNotFound" => Results.NotFound(new { error.Code, error.Message }),
            "Reporting.DonorAccessForbidden" or "Reporting.RecipientAccessForbidden" => Results.Json(new { error.Code, error.Message }, statusCode: StatusCodes.Status403Forbidden),
            _ => Results.Problem(error.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
}
