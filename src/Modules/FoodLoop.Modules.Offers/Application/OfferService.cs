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

public sealed record DonorOfferListItem(
    Guid Id,
    Guid DonorOrganizationId,
    string Title,
    FoodCategory Category,
    MeasurementUnit Unit,
    FoodOfferStatus Status,
    decimal TotalQuantity,
    decimal ReservedQuantity,
    decimal AvailableQuantity,
    DateTimeOffset? PickupWindowStartUtc,
    DateTimeOffset? PickupWindowEndUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record AdjustOfferQuantityRequest(decimal NewTotalQuantity);

public sealed record CancelOfferRequest(string Reason);

public sealed record PagedOffersResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record OfferAuditRecordResponse(
    Guid Id,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid? ActorAccountId,
    OfferAuditEventType EventType,
    FoodOfferStatus? PreviousStatus,
    FoodOfferStatus NewStatus,
    decimal? PreviousTotalQuantity,
    decimal NewTotalQuantity,
    decimal? PreviousReservedQuantity,
    decimal NewReservedQuantity,
    string Summary,
    DateTimeOffset OccurredAtUtc);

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
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    string? CancellationReason,
    DateTimeOffset? CancelledAtUtc);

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

    Task<Result<FoodOfferResponse>> PublishAsync(
        Guid offerId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> AdjustQuantityAsync(
        Guid offerId,
        Guid actorAccountId,
        AdjustOfferQuantityRequest request,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> CancelAsync(
        Guid offerId,
        Guid actorAccountId,
        CancelOfferRequest request,
        CancellationToken cancellationToken);

    Task<Result<FoodOfferResponse>> GetByIdAsync(
        Guid offerId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<PagedOffersResult<DonorOfferListItem>>> ListByDonorOrganizationAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        FoodOfferStatus? statusFilter,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<OfferAuditRecordResponse>>> GetAuditHistoryAsync(
        Guid offerId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<PublicPublishedOfferResponse>> GetPublicOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages food offer draft creation, updates, and lifecycle transitions with organization ownership guards.
/// </summary>
public sealed class OfferService(
    OffersDbContext dbContext,
    IDonorOrganizationGuard donorGuard,
    IOfferSafetyPolicy safetyPolicy,
    IOfferListingRestrictionPolicy listingRestrictionPolicy,
    IOfferAuditLogger auditLogger,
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
        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.DraftCreated,
            previousStatus: null,
            previousTotalQuantity: null,
            previousReservedQuantity: null,
            $"Created draft offer '{offer.Title}' ({offer.TotalQuantity} {offer.Unit}).");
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

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.PickupUpdated,
            offer.Status,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            $"Updated pickup window and location ({offer.PickupCity}, {offer.PickupDistrict}).");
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

        if (Enum.IsDefined(request.Category))
        {
            var categoryDef = FoodCategoryUnitCatalog.Categories.Single(c => c.Category == request.Category);
            var restriction = await listingRestrictionPolicy.EvaluateListingAsync(
                categoryDef.Code,
                request.Title,
                request.Description,
                cancellationToken);

            if (!restriction.IsAllowed)
            {
                return Result.Failure<FoodOfferResponse>(
                    new Error(
                        restriction.FailureCode ?? "safety.listing_restricted",
                        restriction.FailureReason ?? "Listing violates current safety policy restrictions."));
            }
        }

        var prevQty = offer.TotalQuantity;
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

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.DraftUpdated,
            offer.Status,
            prevQty,
            offer.ReservedQuantity,
            $"Updated draft offer '{offer.Title}'.");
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

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.SafetyUpdated,
            offer.Status,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            $"Updated donor safety declaration ({offer.StorageCondition}).");
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> PublishAsync(
        Guid offerId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        var access = await donorGuard.CheckPublishEligibilityAsync(
            offer.DonorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            var code = access.Status switch
            {
                DonorOfferAccessStatus.OrganizationNotFound => "offers.organization_not_found",
                DonorOfferAccessStatus.NotVerifiedOrSuspended => "offers.donor_not_verified_or_suspended",
                _ => "offers.forbidden"
            };

            return Result.Failure<FoodOfferResponse>(
                new Error(code, access.FailureReason ?? "Donor organization is not eligible to publish offers."));
        }

        if (!FoodOfferLifecycleStateMachine.CanTransition(offer.Status, FoodOfferStatus.Published))
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.invalid_transition", $"Cannot publish offer from '{offer.Status}' status."));
        }

        var now = timeProvider.GetUtcNow();
        var categoryDef = FoodCategoryUnitCatalog.Categories.Single(c => c.Category == offer.Category);

        var restrictionResult = await listingRestrictionPolicy.EvaluateListingAsync(
            categoryDef.Code,
            offer.Title,
            offer.Description,
            cancellationToken);

        if (!restrictionResult.IsAllowed)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error(
                    restrictionResult.FailureCode ?? "safety.listing_restricted",
                    restrictionResult.FailureReason ?? "Listing violates current safety policy restrictions."));
        }

        var safetyResult = safetyPolicy.EvaluateForPublish(
            new OfferSafetyPolicyInput(
                categoryDef.Code,
                categoryDef.RequiresColdChainByDefault,
                offer.StorageCondition?.ToString(),
                offer.AllergenInfo,
                offer.PreparedAtUtc,
                offer.BestBeforeUtc,
                offer.PickupWindowEndUtc,
                offer.DonorSafetyAttestationConfirmed,
                offer.HandlingNotes),
            now);

        if (!safetyResult.IsAllowed)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error(
                    safetyResult.FailureCode ?? "offers.safety_policy_rejected",
                    safetyResult.FailureReason ?? "Offer does not satisfy mandatory food safety policy."));
        }

        var prevStatus = offer.Status;
        try
        {
            offer.PublishForMarketplace(now);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.incomplete_for_publish", ex.Message));
        }

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.Published,
            prevStatus,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            "Published food offer to marketplace.");
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> AdjustQuantityAsync(
        Guid offerId,
        Guid actorAccountId,
        AdjustOfferQuantityRequest request,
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
                new Error("offers.forbidden", access.FailureReason ?? "You do not have permission to adjust this offer's quantity."));
        }

        var prevStatus = offer.Status;
        var prevQty = offer.TotalQuantity;
        try
        {
            offer.AdjustTotalQuantity(request.NewTotalQuantity, timeProvider.GetUtcNow());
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

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.QuantityAdjusted,
            prevStatus,
            prevQty,
            offer.ReservedQuantity,
            $"Adjusted total quantity from {prevQty} to {offer.TotalQuantity}.");
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<FoodOfferResponse>> CancelAsync(
        Guid offerId,
        Guid actorAccountId,
        CancelOfferRequest request,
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
                new Error("offers.forbidden", access.FailureReason ?? "You do not have permission to cancel this offer."));
        }

        var prevStatus = offer.Status;
        try
        {
            offer.CancelWithReason(request.Reason, timeProvider.GetUtcNow());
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

        auditLogger.Record(
            offer,
            actorAccountId,
            OfferAuditEventType.Cancelled,
            prevStatus,
            offer.TotalQuantity,
            offer.ReservedQuantity,
            $"Cancelled offer: {offer.CancellationReason}");
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<IReadOnlyList<OfferAuditRecordResponse>>> GetAuditHistoryAsync(
        Guid offerId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .Select(o => new { o.Id, o.DonorOrganizationId })
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<IReadOnlyList<OfferAuditRecordResponse>>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        if (!isAdministrator)
        {
            var access = await donorGuard.CheckDraftAccessAsync(
                offer.DonorOrganizationId,
                actorAccountId,
                cancellationToken);

            if (access.Status != DonorOfferAccessStatus.Allowed)
            {
                return Result.Failure<IReadOnlyList<OfferAuditRecordResponse>>(
                    new Error("offers.forbidden", access.FailureReason ?? "You are not authorized to view audit records for this offer."));
            }
        }

        var records = await dbContext.OfferAuditRecords
            .AsNoTracking()
            .Where(r => r.OfferId == offerId)
            .OrderBy(r => r.OccurredAtUtc)
            .ThenBy(r => r.Id)
            .Select(r => new OfferAuditRecordResponse(
                r.Id,
                r.OfferId,
                r.DonorOrganizationId,
                r.ActorAccountId,
                r.EventType,
                r.PreviousStatus,
                r.NewStatus,
                r.PreviousTotalQuantity,
                r.NewTotalQuantity,
                r.PreviousReservedQuantity,
                r.NewReservedQuantity,
                r.Summary,
                r.OccurredAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<OfferAuditRecordResponse>>(records);
    }

    public async Task<Result<FoodOfferResponse>> GetByIdAsync(
        Guid offerId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null)
        {
            return Result.Failure<FoodOfferResponse>(
                new Error("offers.not_found", "Food offer was not found."));
        }

        if (!isAdministrator)
        {
            var access = await donorGuard.CheckDraftAccessAsync(
                offer.DonorOrganizationId,
                actorAccountId,
                cancellationToken);

            if (access.Status != DonorOfferAccessStatus.Allowed)
            {
                return Result.Failure<FoodOfferResponse>(
                    new Error("offers.forbidden", access.FailureReason ?? "You are not authorized to view this food offer."));
            }
        }

        return Result.Success(MapResponse(offer));
    }

    public async Task<Result<PagedOffersResult<DonorOfferListItem>>> ListByDonorOrganizationAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        FoodOfferStatus? statusFilter,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (page < 1)
        {
            return Result.Failure<PagedOffersResult<DonorOfferListItem>>(
                new Error("offers.invalid_pagination", "Page must be at least 1."));
        }

        if (pageSize < 1 || pageSize > 50)
        {
            return Result.Failure<PagedOffersResult<DonorOfferListItem>>(
                new Error("offers.invalid_pagination", "PageSize must be between 1 and 50."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(
            donorOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            var code = access.Status == DonorOfferAccessStatus.OrganizationNotFound
                ? "offers.organization_not_found"
                : "offers.forbidden";

            return Result.Failure<PagedOffersResult<DonorOfferListItem>>(
                new Error(code, access.FailureReason ?? "You are not authorized to list offers for this organization."));
        }

        var query = dbContext.FoodOffers
            .AsNoTracking()
            .Where(o => o.DonorOrganizationId == donorOrganizationId);

        if (statusFilter.HasValue)
        {
            query = query.Where(o => o.Status == statusFilter.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var items = await query
            .OrderByDescending(o => o.UpdatedAtUtc)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new DonorOfferListItem(
                o.Id,
                o.DonorOrganizationId,
                o.Title,
                o.Category,
                o.Unit,
                o.Status,
                o.TotalQuantity,
                o.ReservedQuantity,
                o.TotalQuantity - o.ReservedQuantity - o.CollectedQuantity,
                o.PickupWindowStartUtc,
                o.PickupWindowEndUtc,
                o.ExpiresAtUtc,
                o.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success(new PagedOffersResult<DonorOfferListItem>(
            items,
            page,
            pageSize,
            totalCount,
            totalPages));
    }

    public async Task<Result<PublicPublishedOfferResponse>> GetPublicOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var offer = await dbContext.FoodOffers
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);

        if (offer is null ||
            offer.Status is not (FoodOfferStatus.Published or FoodOfferStatus.PartiallyReserved or FoodOfferStatus.FullyReserved))
        {
            return Result.Failure<PublicPublishedOfferResponse>(
                new Error("offers.not_found", "Published food offer was not found."));
        }

        return Result.Success(PublicPublishedOfferResponse.FromOffer(offer));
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
            offer.UpdatedAtUtc,
            offer.PublishedAtUtc,
            offer.CancellationReason,
            offer.CancelledAtUtc);
}
