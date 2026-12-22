using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Safety module reference, disclosure, and admin listing policy endpoints onto the versioned API route group.
/// </summary>
public static class SafetyEndpoints
{
    public static RouteGroupBuilder MapSafetyEndpoints(this RouteGroupBuilder v1)
    {
        var safety = v1.MapGroup("/safety")
            .RequireAuthorization();

        safety.MapGet("/allergens", () => Results.Ok(new
        {
            allergens = AllergenReferenceCatalog.Items,
            disclosureStatuses = Enum.GetNames<AllergenDisclosureStatus>(),
            nonInferenceNotice = "Missing or unknown allergen disclosures never imply allergen-free food. FoodLoop does not certify food safety or allergen absence."
        })).AllowAnonymous();

        safety.MapPost("/traces/offers/{offerId:guid}", async (
                Guid offerId,
                RegisterOfferTraceRequest request,
                ClaimsPrincipal user,
                IDonorOrganizationGuard donorGuard,
                ISafetyTraceService traceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                if (!user.IsInRole(PlatformRole.Administrator.ToString()))
                {
                    var access = await donorGuard.CheckDraftAccessAsync(request.DonorOrganizationId, accountId, cancellationToken);
                    if (access.Status != DonorOfferAccessStatus.Allowed)
                    {
                        return Results.Problem(
                            title: access.FailureReason ?? "Forbidden.",
                            statusCode: StatusCodes.Status403Forbidden,
                            type: "https://httpstatuses.io/403",
                            extensions: new Dictionary<string, object?> { ["code"] = "safety.trace_forbidden" });
                    }
                }

                var result = await traceService.RegisterOfferTraceAsync(
                    offerId,
                    request.DonorOrganizationId,
                    accountId,
                    request.DonorBatchReference,
                    cancellationToken);

                return result.IsFailure
                    ? MapTraceError(result.Error)
                    : Results.Created($"/api/v1/safety/traces/offers/{offerId}", result.Value);
            });

        safety.MapPost("/traces/offers/{offerId:guid}/claim", async (
                Guid offerId,
                LinkTraceClaimRequest request,
                ClaimsPrincipal user,
                ISafetyTraceService traceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await traceService.LinkClaimAsync(offerId, request.ClaimId, accountId, cancellationToken);
                return result.IsFailure ? MapTraceError(result.Error) : Results.Ok(result.Value);
            });

        safety.MapPost("/traces/offers/{offerId:guid}/collection", async (
                Guid offerId,
                LinkTraceCollectionRequest request,
                ClaimsPrincipal user,
                ISafetyTraceService traceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await traceService.LinkCollectionAsync(offerId, request.CollectionId, accountId, cancellationToken);
                return result.IsFailure ? MapTraceError(result.Error) : Results.Ok(result.Value);
            });

        safety.MapGet("/traces/offers/{offerId:guid}", async (
                Guid offerId,
                ISafetyTraceService traceService,
                CancellationToken cancellationToken) =>
            {
                var result = await traceService.GetByOfferIdAsync(offerId, cancellationToken);
                return result.IsFailure ? MapTraceError(result.Error) : Results.Ok(result.Value);
            });

        var adminSafety = v1.MapGroup("/admin/safety/listing-policies")
            .RequireAuthorization(AuthorizationPolicies.RequireAdministrator);

        adminSafety.MapGet("/", async (
                ISafetyListingPolicyService policyService,
                CancellationToken cancellationToken) =>
            {
                var policies = await policyService.GetPoliciesAsync(cancellationToken);
                return Results.Ok(policies);
            });

        adminSafety.MapPut("/categories/{categoryCode}", async (
                string categoryCode,
                UpsertCategoryListingPolicyRequest request,
                ClaimsPrincipal user,
                ISafetyListingPolicyService policyService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await policyService.UpsertCategoryRuleAsync(
                    categoryCode,
                    request,
                    adminAccountId,
                    cancellationToken);

                if (result.IsFailure)
                {
                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400",
                        extensions: new Dictionary<string, object?> { ["code"] = result.Error.Code });
                }

                return Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpsertCategoryListingPolicyRequest>>();

        adminSafety.MapPut("/settings", async (
                UpdateSafetyPolicySettingsRequest request,
                ClaimsPrincipal user,
                ISafetyListingPolicyService policyService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var adminAccountId))
                {
                    return Results.Unauthorized();
                }

                var result = await policyService.UpdateSettingsAsync(request, adminAccountId, cancellationToken);
                return Results.Ok(result.Value);
            });

        return v1;
    }

    private static IResult MapTraceError(Error error)
    {
        var statusCode = error.Code switch
        {
            "safety.trace_not_found" => StatusCodes.Status404NotFound,
            "safety.trace_already_registered" or "safety.trace_claim_already_linked" or "safety.trace_claim_conflict" or "safety.trace_collection_already_linked" or "safety.trace_collection_conflict" or "safety.trace_claim_required_before_collection" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }
}

public sealed record RegisterOfferTraceRequest(Guid DonorOrganizationId, string? DonorBatchReference);

public sealed record LinkTraceClaimRequest(Guid ClaimId);

public sealed record LinkTraceCollectionRequest(Guid CollectionId);

/// <summary>
/// FluentValidation rules for <see cref="UpsertCategoryListingPolicyRequest"/>.
/// </summary>
public sealed class UpsertCategoryListingPolicyRequestValidator : AbstractValidator<UpsertCategoryListingPolicyRequest>
{
    public UpsertCategoryListingPolicyRequestValidator()
    {
        RuleFor(x => x.BlockedKeywordsCsv).MaximumLength(1000);
        RuleFor(x => x.RestrictionReason)
            .NotEmpty()
            .MaximumLength(500)
            .When(x => !x.IsPublishingPermitted);
    }
}
