using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

public sealed record CreateDraftOfferRequest(
    Guid DonorOrganizationId,
    string Title,
    string Description,
    FoodCategory Category,
    MeasurementUnit Unit,
    decimal TotalQuantity);

public sealed record UpdateOfferPickupRequest(
    DateTimeOffset PickupWindowStartUtc,
    DateTimeOffset PickupWindowEndUtc,
    DateTimeOffset ExpiresAtUtc,
    string PickupAddress,
    string PickupCity,
    string PickupDistrict,
    double PickupLatitude,
    double PickupLongitude);

public sealed record UpdateOfferDraftRequest(
    string Title,
    string Description,
    FoodCategory Category,
    MeasurementUnit Unit,
    decimal TotalQuantity);

public sealed record UpdateOfferSafetyDetailsRequest(
    StorageCondition StorageCondition,
    string AllergenInfo,
    string? HandlingNotes,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset BestBeforeUtc,
    bool DonorSafetyAttestationConfirmed);

public sealed record FoodOfferResponse(
    Guid Id,
    Guid DonorOrganizationId,
    Guid CreatedByAccountId,
    string Title,
    string Description,
    FoodCategory Category,
    MeasurementUnit Unit,
    FoodOfferStatus Status,
    decimal TotalQuantity,
    decimal ReservedQuantity,
    decimal CollectedQuantity,
    decimal AvailableQuantity,
    DateTimeOffset? PickupWindowStartUtc,
    DateTimeOffset? PickupWindowEndUtc,
    DateTimeOffset? ExpiresAtUtc,
    string? PickupAddress,
    string? PickupCity,
    string? PickupDistrict,
    double? PickupLatitude,
    double? PickupLongitude,
    bool HasValidPickupLocationAndWindow,
    StorageCondition? StorageCondition,
    string? AllergenInfo,
    string? HandlingNotes,
    DateTimeOffset? PreparedAtUtc,
    DateTimeOffset? BestBeforeUtc,
    bool DonorSafetyAttestationConfirmed,
    bool HasSafetyDetails,
    int ConcurrencyVersion,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public interface IOfferService
{
    Task<Result<FoodOfferResponse>> CreateDraftAsync(
        Guid actorAccountId,
        CreateDraftOfferRequest request,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> UpdatePickupAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferPickupRequest request,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> UpdateDraftAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferDraftRequest request,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> UpdateSafetyDetailsAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferSafetyDetailsRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages food offer draft creation, updates, and lifecycle transitions with organization ownership guards.
/// </summary>
public sealed class OfferService(
    OffersDbContext dbContext,
    IDonorOrganizationGuard donorGuard,
    TimeProvider timeProvider) : IOfferService
{
    public async Task<Result<FoodOfferResponse>> CreateDraftAsync(
        Guid actorAccountId,
        CreateDraftOfferRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (actorAccountId == Guid.Empty)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_actor", "Authenticated account identifier is required."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(
            request.DonorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            var code = access.Status == DonorOfferAccessStatus.OrganizationNotFound
                ? "offers.organization_not_found"
                : "offers.forbidden";

            return Result.Failure<FoodOfferResponse>(
                new Error(code, access.FailureReason ?? "You do not have permission to create offers for this organization."));
        }

        FoodOffer offer;
        try
        {
            offer = FoodOffer.CreateDraft(
                request.DonorOrganizationId,
                actorAccountId,
                request.Title,
                request.Description,
                request.Category,
                request.Unit,
                request.TotalQuantity,
                timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_input", ex.Message));
        }

        dbContext.FoodOffers.Add(offer);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> UpdatePickupAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferPickupRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var offer = await dbContext.FoodOffers
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.forbidden", access.FailureReason ?? "You do not have permission to update this offer."));
        }

        try
        {
            offer.SetPickupWindowAndLocation(
                request.PickupWindowStartUtc,
                request.PickupWindowEndUtc,
                request.ExpiresAtUtc,
                request.PickupAddress,
                request.PickupCity,
                request.PickupDistrict,
                request.PickupLatitude,
                request.PickupLongitude,
                timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_transition", ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_input", ex.Message));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> UpdateDraftAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferDraftRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var offer = await dbContext.FoodOffers
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.forbidden", access.FailureReason ?? "You do not have permission to update this offer."));
        }

        try
        {
            offer.UpdateDraftDetails(
                request.Title,
                request.Description,
                request.Category,
                request.Unit,
                request.TotalQuantity,
                timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_transition", ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_input", ex.Message));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> UpdateSafetyDetailsAsync(
        Guid offerId,
        Guid actorAccountId,
        UpdateOfferSafetyDetailsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var offer = await dbContext.FoodOffers
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.forbidden", access.FailureReason ?? "You do not have permission to update this offer."));
        }

        try
        {
            offer.SetSafetyDetails(
                request.StorageCondition,
                request.AllergenInfo,
                request.HandlingNotes,
                request.PreparedAtUtc,
                request.BestBeforeUtc,
                request.DonorSafetyAttestationConfirmed,
                timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_transition", ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_input", ex.Message));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    internal static FoodOfferResponse MapResponse(FoodOffer offer) =>
        new(
            offer.Id,
            offer.DonorOrganizationId,
            offer.CreatedByAccountId,
            offer.Title,
            offer.Description,
            offer.Category,
            offer.Unit,
            offer.Status,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            offer.CollectedQuantity,
            offer.AvailableQuantity,
            offer.PickupWindowStartUtc,
            offer.PickupWindowEndUtc,
            offer.ExpiresAtUtc,
            offer.PickupAddress,
            offer.PickupCity,
            offer.PickupDistrict,
            offer.PickupLatitude,
            offer.PickupLongitude,
            offer.HasValidPickupLocationAndWindow,
            offer.StorageCondition,
            offer.AllergenInfo,
            offer.HandlingNotes,
            offer.PreparedAtUtc,
            offer.BestBeforeUtc,
            offer.DonorSafetyAttestationConfirmed,
            offer.HasSafetyDetails,
            offer.ConcurrencyVersion,
            offer.CreatedAtUtc,
            offer.UpdatedAtUtc);
}
