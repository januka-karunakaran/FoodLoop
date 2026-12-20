using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.Modules.Safety.Application;
using FoodLoop.Modules.Safety.Domain;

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

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }
}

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
