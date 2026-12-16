using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Offers.Application;

public sealed record CreateDraftOfferRequest(
    Guid DonorOrganizationId,
    string Title,
    string Description,
    FoodCategory Category,
    MeasurementUnit Unit,
    decimal TotalQuantity);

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
    int ConcurrencyVersion,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public interface IOfferService
{
    Task<Result<FoodOfferResponse>> CreateDraftAsync(
        Guid actorAccountId,
        CreateDraftOfferRequest request,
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
            offer.ConcurrencyVersion,
            offer.CreatedAtUtc,
            offer.UpdatedAtUtc);
}
