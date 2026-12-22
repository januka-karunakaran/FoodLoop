using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Identity.Domain;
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

        offers.MapPut("/{offerId:guid}/pickup", async (
                Guid offerId,
                UpdateOfferPickupRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.UpdatePickupAsync(offerId, accountId, request, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdateOfferPickupRequest>>();

        offers.MapPut("/{offerId:guid}", async (
                Guid offerId,
                UpdateOfferDraftRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.UpdateDraftAsync(offerId, accountId, request, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdateOfferDraftRequest>>();

        offers.MapPut("/{offerId:guid}/safety", async (
                Guid offerId,
                UpdateOfferSafetyDetailsRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.UpdateSafetyDetailsAsync(offerId, accountId, request, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<UpdateOfferSafetyDetailsRequest>>();

        offers.MapPost("/{offerId:guid}/publish", async (
                Guid offerId,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.PublishAsync(offerId, accountId, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            });

        offers.MapPatch("/{offerId:guid}/quantity", async (
                Guid offerId,
                AdjustOfferQuantityRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.AdjustQuantityAsync(offerId, accountId, request, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<AdjustOfferQuantityRequest>>();

        offers.MapPost("/{offerId:guid}/cancel", async (
                Guid offerId,
                CancelOfferRequest request,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.CancelAsync(offerId, accountId, request, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<CancelOfferRequest>>();

        offers.MapGet("/{offerId:guid}", async (
                Guid offerId,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await offerService.GetByIdAsync(offerId, accountId, isAdmin, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            });

        offers.MapGet("/{offerId:guid}/audit-records", async (
                Guid offerId,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(nameof(PlatformRole.Administrator));
                var result = await offerService.GetAuditHistoryAsync(offerId, accountId, isAdmin, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            });

        offers.MapGet("/{offerId:guid}/public", async (
                Guid offerId,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                var result = await offerService.GetPublicOfferAsync(offerId, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AllowAnonymous();

        offers.MapGet("/donor/{donorOrganizationId:guid}", async (
                Guid donorOrganizationId,
                FoodOfferStatus? status,
                int? page,
                int? pageSize,
                ClaimsPrincipal user,
                IOfferService offerService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await offerService.ListByDonorOrganizationAsync(
                    donorOrganizationId,
                    accountId,
                    status,
                    page ?? 1,
                    pageSize ?? 20,
                    cancellationToken);

                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            });

        offers.MapPost("/{offerId:guid}/photos", async (
                Guid offerId,
                IFormFile? file,
                ClaimsPrincipal user,
                IOfferPhotoService photoService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                if (file is null)
                {
                    return Results.Problem(
                        title: "Photo file is required.",
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400",
                        extensions: new Dictionary<string, object?> { ["code"] = "offers.photo_required" });
                }

                await using var stream = file.OpenReadStream();
                var result = await photoService.UploadAsync(
                    offerId,
                    accountId,
                    file.FileName,
                    file.ContentType,
                    stream,
                    cancellationToken);

                if (result.IsFailure)
                {
                    return MapOfferError(result.Error);
                }

                return Results.Created($"/api/v1/offers/{offerId}/photos/{result.Value.Id}", result.Value);
            })
            .DisableAntiforgery();

        offers.MapGet("/{offerId:guid}/photos", async (
                Guid offerId,
                IOfferPhotoService photoService,
                CancellationToken cancellationToken) =>
            {
                var result = await photoService.ListMetadataAsync(offerId, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.Ok(result.Value);
            })
            .AllowAnonymous();

        offers.MapGet("/{offerId:guid}/photos/{photoId:guid}", async (
                Guid offerId,
                Guid photoId,
                ClaimsPrincipal user,
                HttpContext httpContext,
                IOfferPhotoService photoService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var isAdmin = user.IsInRole(PlatformRole.Administrator.ToString());
                var result = await photoService.GetPhotoContentAsync(offerId, photoId, accountId, isAdmin, cancellationToken);
                if (result.IsFailure)
                {
                    return MapOfferError(result.Error);
                }

                httpContext.Response.Headers.CacheControl = "private, no-store";
                return Results.Stream(result.Value.Content, result.Value.ContentType);
            });

        offers.MapDelete("/{offerId:guid}/photos/{photoId:guid}", async (
                Guid offerId,
                Guid photoId,
                ClaimsPrincipal user,
                IOfferPhotoService photoService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetAccountId(user, out var accountId))
                {
                    return Results.Unauthorized();
                }

                var result = await photoService.DeletePhotoAsync(offerId, photoId, accountId, cancellationToken);
                return result.IsFailure ? MapOfferError(result.Error) : Results.NoContent();
            });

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
            "offers.not_found" or "offers.organization_not_found" or "offers.photo_not_found" or "offers.photo_blob_missing" => StatusCodes.Status404NotFound,
            "offers.forbidden" or "offers.photo_forbidden" or "offers.photo_key_isolation_violation" or "offers.donor_not_verified_or_suspended" => StatusCodes.Status403Forbidden,
            "offers.conflict" or "offers.invalid_transition" or "offers.safety_policy_unwired" or "offers.photo_limit_exceeded" => StatusCodes.Status409Conflict,
            "offers.photo_storage_unavailable" or "offers.photo_storage_delete_failed" => StatusCodes.Status503ServiceUnavailable,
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

/// <summary>
/// FluentValidation rules for <see cref="UpdateOfferPickupRequest"/>.
/// </summary>
public sealed class UpdateOfferPickupRequestValidator : AbstractValidator<UpdateOfferPickupRequest>
{
    public UpdateOfferPickupRequestValidator()
    {
        RuleFor(x => x.PickupWindowEndUtc)
            .GreaterThan(x => x.PickupWindowStartUtc)
            .WithMessage("Pickup window end must be strictly after pickup window start.");

        RuleFor(x => x.ExpiresAtUtc)
            .GreaterThanOrEqualTo(x => x.PickupWindowEndUtc)
            .WithMessage("Offer expiry cannot be earlier than pickup window end.");

        RuleFor(x => x.PickupAddress).NotEmpty().MaximumLength(300);
        RuleFor(x => x.PickupCity).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PickupDistrict).NotEmpty().MaximumLength(100);

        RuleFor(x => x.PickupLatitude)
            .Must(lat => double.IsFinite(lat) && lat >= -90d && lat <= 90d)
            .WithMessage("Latitude must be between -90 and 90.");

        RuleFor(x => x.PickupLongitude)
            .Must(lng => double.IsFinite(lng) && lng >= -180d && lng <= 180d)
            .WithMessage("Longitude must be between -180 and 180.");
    }
}

/// <summary>
/// FluentValidation rules for <see cref="UpdateOfferDraftRequest"/>.
/// </summary>
public sealed class UpdateOfferDraftRequestValidator : AbstractValidator<UpdateOfferDraftRequest>
{
    public UpdateOfferDraftRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty()
            .MinimumLength(FoodOffer.MinTitleLength)
            .MaximumLength(FoodOffer.MaxTitleLength);

        RuleFor(x => x.Description)
            .MaximumLength(FoodOffer.MaxDescriptionLength);

        RuleFor(x => x.Category).IsInEnum();
        RuleFor(x => x.Unit).IsInEnum();

        RuleFor(x => x.TotalQuantity)
            .GreaterThan(0m)
            .Must(q => decimal.Round(q, FoodOffer.QuantityScale) == q)
            .WithMessage($"Quantity cannot have more than {FoodOffer.QuantityScale} decimal places.");

        RuleFor(x => x)
            .Must(x => FoodCategoryUnitCatalog.IsCompatible(x.Category, x.Unit))
            .WithMessage("Measurement unit is not compatible with the selected food category.");
    }
}

/// <summary>
/// FluentValidation rules for <see cref="UpdateOfferSafetyDetailsRequest"/>.
/// </summary>
public sealed class UpdateOfferSafetyDetailsRequestValidator : AbstractValidator<UpdateOfferSafetyDetailsRequest>
{
    public UpdateOfferSafetyDetailsRequestValidator()
    {
        RuleFor(x => x.StorageCondition).IsInEnum();
        RuleFor(x => x.AllergenInfo).NotEmpty().MaximumLength(500);
        RuleFor(x => x.HandlingNotes).MaximumLength(1000).When(x => !string.IsNullOrWhiteSpace(x.HandlingNotes));
        RuleFor(x => x.BestBeforeUtc)
            .GreaterThan(x => x.PreparedAtUtc!.Value)
            .When(x => x.PreparedAtUtc.HasValue)
            .WithMessage("Best-before timestamp must be after prepared timestamp.");
    }
}

/// <summary>
/// FluentValidation rules for <see cref="AdjustOfferQuantityRequest"/>.
/// </summary>
public sealed class AdjustOfferQuantityRequestValidator : AbstractValidator<AdjustOfferQuantityRequest>
{
    public AdjustOfferQuantityRequestValidator()
    {
        RuleFor(x => x.NewTotalQuantity)
            .GreaterThan(0m)
            .Must(q => decimal.Round(q, FoodOffer.QuantityScale) == q)
            .WithMessage($"Quantity cannot have more than {FoodOffer.QuantityScale} decimal places.");
    }
}

/// <summary>
/// FluentValidation rules for <see cref="CancelOfferRequest"/>.
/// </summary>
public sealed class CancelOfferRequestValidator : AbstractValidator<CancelOfferRequest>
{
    public CancelOfferRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(500);
    }
}
