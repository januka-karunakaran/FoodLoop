using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.SharedKernel;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Offers module endpoints onto the versioned API route group.
/// </summary>
public static class OffersEndpoints
{
    public static RouteGroupBuilder MapOffersEndpoints(this RouteGroupBuilder v1)
    {
        var offers = v1.MapGroup("/offers")
            .RequireAuthorization();

        offers.MapGet("/reference-data", async (
                IOfferReferenceDataService referenceDataService,
                CancellationToken cancellationToken) =>
            {
                var data = await referenceDataService.GetReferenceDataAsync(cancellationToken);
                return Results.Ok(data);
            })
            .AllowAnonymous();

        offers.MapPost("/", async (
                CreateDraftOfferRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.CreateDraftAsync(accountId, request, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOfferError(result.Error);
                }

                return Results.Created($"/api/v1/offers/{result.Value.Id}", result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CreateDraftOfferRequest>>();

        return v1;
    }

    private static bool TryGetAccountId(ClaimsPrincipal user, out Guid accountId)
    {
        var raw = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out accountId) && accountId != Guid.Empty;
    }

    private static IResult MapOfferError(Error error)
    {
        var statusCode = error.Code switch
        {
            "offers.not_found" or "offers.organization_not_found" => StatusCodes.Status404NotFound,
            "offers.forbidden" => StatusCodes.Status403Forbidden,
            "offers.conflict" or "offers.invalid_transition" => StatusCodes.Status409Conflict,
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
}

/// <summary>
/// FluentValidation rules for <see cref="CreateDraftOfferRequest"/>.
/// </summary>
public sealed class CreateDraftOfferRequestValidator : AbstractValidator<CreateDraftOfferRequest>
{
    public CreateDraftOfferRequestValidator()
    {
        RuleFor(x => x.DonorOrganizationId)
            .NotEmpty();

        RuleFor(x => x.Title)
            .NotEmpty()
            .MinimumLength(FoodOffer.MinTitleLength)
            .MaximumLength(FoodOffer.MaxTitleLength);

        RuleFor(x => x.Description)
            .MaximumLength(FoodOffer.MaxDescriptionLength);

        RuleFor(x => x.Category)
            .IsInEnum();

        RuleFor(x => x.Unit)
            .IsInEnum();

        RuleFor(x => x.TotalQuantity)
            .GreaterThan(0m)
            .Must(q => decimal.Round(q, FoodOffer.QuantityScale) == q)
            .WithMessage($"Quantity cannot have more than {FoodOffer.QuantityScale} decimal places.");

        RuleFor(x => x)
            .Must(x => FoodCategoryUnitCatalog.IsCompatible(x.Category, x.Unit))
            .WithMessage("Measurement unit is not compatible with the selected food category.");
    }
}
