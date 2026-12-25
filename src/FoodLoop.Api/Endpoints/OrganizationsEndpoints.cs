using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Organizations module endpoints onto the versioned API route group.
/// </summary>
public static class OrganizationsEndpoints
{
    public static RouteGroupBuilder MapOrganizationsEndpoints(this RouteGroupBuilder v1)
    {
        var orgs = v1.MapGroup("/organizations")
            .RequireAuthorization();

        orgs.MapPost("/", async (
                CreateOrganizationRequest request,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await organizationService.CreateAsync(accountId, request, cancellationToken);
                if (result.IsFailure)
                {
                    var statusCode = result.Error.Code is "organizations.duplicate_name" or "organizations.conflict"
                        ? StatusCodes.Status409Conflict
                        : StatusCodes.Status400BadRequest;

                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: statusCode,
                        type: $"https://httpstatuses.io/{statusCode}",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Created($"/api/v1/organizations/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CreateOrganizationRequest>>();

        orgs.MapGet("/mine", async (
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var organizations = await organizationService.GetMyOrganizationsAsync(accountId, cancellationToken);
                return Results.Ok(organizations);
            });

        orgs.MapGet("/{organizationId:guid}", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await organizationService.GetByIdAsync(organizationId, accountId, isAdmin, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Ok(result.Value);
            });

        orgs.MapPut("/{organizationId:guid}/profile", async (
                Guid organizationId,
                UpdateOrganizationProfileRequest request,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await organizationService.UpdateProfileAsync(organizationId, accountId, request, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdateOrganizationProfileRequest>>();

        orgs.MapPost("/{organizationId:guid}/evidence", async (
                Guid organizationId,
                IFormFile file,
                ClaimsPrincipal user,
                IVerificationEvidenceService evidenceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                await using var stream = file.OpenReadStream();
                var result = await evidenceService.UploadAsync(
                    organizationId,
                    accountId,
                    file.FileName,
                    file.ContentType,
                    file.Length,
                    stream,
                    cancellationToken);

                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Created(
                    $"/api/v1/organizations/{organizationId}/evidence/{result.Value.Id}/download",
                    result.Value);
            })
            .DisableAntiforgery();

        orgs.MapGet("/{organizationId:guid}/evidence", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IVerificationEvidenceService evidenceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await evidenceService.ListAsync(organizationId, accountId, isAdmin, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Ok(result.Value);
            });

        orgs.MapGet("/{organizationId:guid}/evidence/{evidenceId:guid}/download", async (
                Guid organizationId,
                Guid evidenceId,
                ClaimsPrincipal user,
                HttpContext httpContext,
                IVerificationEvidenceService evidenceService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await evidenceService.DownloadAsync(organizationId, evidenceId, accountId, isAdmin, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                httpContext.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.File(
                    result.Value.Content,
                    result.Value.ContentType,
                    fileDownloadName: result.Value.FileName);
            });

        orgs.MapPost("/{organizationId:guid}/verification/submit", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await organizationService.SubmitForVerificationAsync(organizationId, accountId, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Ok(result.Value);
            });

        orgs.MapGet("/{organizationId:guid}/eligibility", async (
                Guid organizationId,
                string? action,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                IOrganizationEligibilityService eligibilityService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var accessCheck = await organizationService.GetByIdAsync(organizationId, accountId, isAdmin, cancellationToken);
                if (accessCheck.IsFailure)
                {
                    return MapOrganizationError(accessCheck.Error);
                }

                var normalizedAction = action?.Trim().ToLowerInvariant();
                var result = normalizedAction switch
                {
                    "publish" => await eligibilityService.CanPublishOffersAsync(organizationId, accountId, cancellationToken),
                    "claim" => await eligibilityService.CanClaimOffersAsync(organizationId, accountId, cancellationToken),
                    _ => null
                };

                if (result is null)
                {
                    return Results.Problem(
                        title: "Query parameter 'action' must be 'publish' or 'claim'.",
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400");
                }

                return Results.Ok(result);
            });

        orgs.MapPost("/{organizationId:guid}/invitations", async (
                Guid organizationId,
                CreateOrganizationInvitationRequest request,
                ClaimsPrincipal user,
                IOrganizationInvitationService invitationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await invitationService.CreateInvitationAsync(organizationId, accountId, request, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Created($"/api/v1/organizations/{organizationId}/invitations/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CreateOrganizationInvitationRequest>>();

        orgs.MapPost("/invitations/accept", async (
                AcceptOrganizationInvitationRequest request,
                ClaimsPrincipal user,
                IOrganizationInvitationService invitationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var email = user.FindFirst(JwtRegisteredClaimNames.Email)?.Value
                    ?? user.FindFirst(ClaimTypes.Email)?.Value;

                if (string.IsNullOrWhiteSpace(email))
                {
                    return Results.Unauthorized();
                }

                var result = await invitationService.AcceptInvitationAsync(request.Token, accountId, email, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOrganizationError(result.Error);
                }

                return Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<AcceptOrganizationInvitationRequest>>();

        orgs.MapGet("/{organizationId:guid}/members", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await organizationService.ListMembersAsync(organizationId, accountId, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        orgs.MapPost("/{organizationId:guid}/members/{membershipId:guid}/revoke", async (
                Guid organizationId,
                Guid membershipId,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await organizationService.RevokeMembershipAsync(organizationId, membershipId, accountId, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        orgs.MapGet("/{organizationId:guid}/permissions/me", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IOrganizationPermissionResolver permissionResolver,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var permissions = await permissionResolver.ResolveAsync(organizationId, accountId, cancellationToken);
                return Results.Ok(permissions);
            });

        orgs.MapGet("/{organizationId:guid}/audit-events", async (
                Guid organizationId,
                ClaimsPrincipal user,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await organizationService.GetAuditEventsAsync(organizationId, accountId, isAdmin, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        var adminOrgs = v1.MapGroup("/admin/organizations")
            .RequireAuthorization(AuthorizationPolicies.RequireAdministrator);

        adminOrgs.MapGet("/verification-queue", async (
                OrganizationVerificationStatus? status,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var queue = await organizationService.GetVerificationQueueAsync(status, cancellationToken);
                return Results.Ok(queue);
            });

        adminOrgs.MapPost("/{organizationId:guid}/approve", async (
                Guid organizationId,
                VerificationDecisionRequest? request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.ApproveVerificationAsync(organizationId, request?.Notes, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        adminOrgs.MapPost("/{organizationId:guid}/request-more-info", async (
                Guid organizationId,
                VerificationDecisionRequest request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.RequestMoreInfoAsync(organizationId, request.Notes ?? string.Empty, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<VerificationDecisionRequest>>();

        adminOrgs.MapPost("/{organizationId:guid}/reject", async (
                Guid organizationId,
                VerificationDecisionRequest request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.RejectVerificationAsync(organizationId, request.Notes ?? string.Empty, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<VerificationDecisionRequest>>();

        adminOrgs.MapPost("/{organizationId:guid}/suspend", async (
                Guid organizationId,
                SuspendOrganizationRequest request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.SuspendOrganizationAsync(organizationId, request.Reason, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<SuspendOrganizationRequest>>();

        adminOrgs.MapPost("/{organizationId:guid}/reinstate", async (
                Guid organizationId,
                VerificationDecisionRequest? request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.ReinstateOrganizationAsync(organizationId, request?.Notes, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        adminOrgs.MapPost("/{organizationId:guid}/flag", async (
                Guid organizationId,
                SuspendOrganizationRequest request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.FlagOrganizationAsync(organizationId, request.Reason, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<SuspendOrganizationRequest>>();

        adminOrgs.MapPost("/{organizationId:guid}/clear-flag", async (
                Guid organizationId,
                VerificationDecisionRequest? request,
                IOrganizationService organizationService,
                CancellationToken cancellationToken) =>
            {
                var result = await organizationService.ClearOrganizationFlagAsync(organizationId, request?.Notes, cancellationToken);
                return result.IsFailure ? MapOrganizationError(result.Error) : Results.Ok(result.Value);
            });

        return v1;
    }

    private static IResult MapOrganizationError(FoodLoop.SharedKernel.Error error)
    {
        var statusCode = error.Code switch
        {
            "organizations.not_found" or "organizations.evidence_not_found" or "organizations.membership_not_found" => StatusCodes.Status404NotFound,
            "organizations.forbidden" or "organizations.invitation_wrong_identity" => StatusCodes.Status403Forbidden,
            "organizations.duplicate_name" or "organizations.conflict" or "organizations.invalid_transition" or "organizations.invitation_already_accepted" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Problem(
            title: error.Message,
            statusCode: statusCode,
            type: $"https://httpstatuses.io/{statusCode}",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = error.Code
            });
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }
}

/// <summary>
/// FluentValidation rules for <see cref="CreateOrganizationRequest"/>.
/// </summary>
public sealed class CreateOrganizationRequestValidator : AbstractValidator<CreateOrganizationRequest>
{
    public CreateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MinimumLength(Organization.MinNameLength)
            .MaximumLength(Organization.MaxNameLength);

        RuleFor(x => x.Type)
            .IsInEnum();

        RuleFor(x => x.RegistrationNumber)
            .MaximumLength(Organization.MaxRegistrationNumberLength)
            .When(x => !string.IsNullOrWhiteSpace(x.RegistrationNumber));
    }
}

/// <summary>
/// FluentValidation rules for <see cref="UpdateOrganizationProfileRequest"/>.
/// </summary>
public sealed class UpdateOrganizationProfileRequestValidator : AbstractValidator<UpdateOrganizationProfileRequest>
{
    public UpdateOrganizationProfileRequestValidator()
    {
        RuleFor(x => x.AddressLine1).NotEmpty().MaximumLength(200);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.District).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PostalCode).MaximumLength(20).When(x => !string.IsNullOrWhiteSpace(x.PostalCode));
        RuleFor(x => x.ContactPhone).NotEmpty().MaximumLength(40);
        RuleFor(x => x.ContactEmail).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(x => x.ServiceAreaDescription).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude.HasValue);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude.HasValue);
        RuleFor(x => x)
            .Must(x => x.Latitude.HasValue == x.Longitude.HasValue)
            .WithMessage("Latitude and longitude must either both be provided or both be omitted.");
    }
}

/// <summary>
/// FluentValidation rules for admin verification decisions requiring explanatory notes.
/// </summary>
public sealed class VerificationDecisionRequestValidator : AbstractValidator<VerificationDecisionRequest>
{
    public VerificationDecisionRequestValidator()
    {
        RuleFor(x => x.Notes)
            .NotEmpty()
            .MaximumLength(2000);
    }
}

/// <summary>
/// FluentValidation rules for <see cref="SuspendOrganizationRequest"/>.
/// </summary>
public sealed class SuspendOrganizationRequestValidator : AbstractValidator<SuspendOrganizationRequest>
{
    public SuspendOrganizationRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(1000);
    }
}

/// <summary>
/// FluentValidation rules for <see cref="CreateOrganizationInvitationRequest"/>.
/// </summary>
public sealed class CreateOrganizationInvitationRequestValidator : AbstractValidator<CreateOrganizationInvitationRequest>
{
    public CreateOrganizationInvitationRequestValidator()
    {
        RuleFor(x => x.InvitedEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(320);

        RuleFor(x => x.Role)
            .Must(role => role == OrganizationRole.Staff || role == OrganizationRole.Collector)
            .WithMessage("Invitations may only grant Staff or Collector roles.");
    }
}

/// <summary>
/// FluentValidation rules for <see cref="AcceptOrganizationInvitationRequest"/>.
/// </summary>
public sealed class AcceptOrganizationInvitationRequestValidator : AbstractValidator<AcceptOrganizationInvitationRequest>
{
    public AcceptOrganizationInvitationRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty()
            .MaximumLength(512);
    }
}
