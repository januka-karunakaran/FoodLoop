using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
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
