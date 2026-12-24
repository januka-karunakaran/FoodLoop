using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Claims.Application;

public sealed record ClaimListResponse(
    IReadOnlyList<ClaimResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record ClaimPrivatePickupDetailsResponse(
    Guid ClaimId,
    Guid OfferId,
    ClaimStatus ClaimStatus,
    string PickupAddress,
    string PickupCity,
    string PickupDistrict,
    double Latitude,
    double Longitude,
    DateTimeOffset PickupWindowStartUtc,
    DateTimeOffset PickupWindowEndUtc,
    string? HandlingNotes);

public interface IClaimQueryService
{
    Task<Result<ClaimListResponse>> ListRecipientClaimsAsync(
        Guid actorAccountId,
        Guid recipientOrganizationId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<ClaimListResponse>> ListDonorClaimsAsync(
        Guid actorAccountId,
        Guid donorOrganizationId,
        Guid? offerId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<ClaimResponse>> GetClaimByIdAsync(
        Guid actorAccountId,
        Guid claimId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<ClaimPrivatePickupDetailsResponse>> GetPrivatePickupDetailsAsync(
        Guid actorAccountId,
        Guid claimId,
        bool isAdministrator,
        CancellationToken cancellationToken);
}

/// <summary>
/// Provides organization-scoped claim listing and detail queries for recipients, donors, and administrators.
/// </summary>
public sealed class ClaimQueryService(
    IClaimQueryRepository queryRepository,
    IRecipientOrganizationGuard recipientGuard,
    IDonorOrganizationGuard donorGuard,
    IOfferPrivatePickupReader? pickupReader = null,
    TimeProvider? timeProvider = null) : IClaimQueryService
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<Result<ClaimListResponse>> ListRecipientClaimsAsync(
        Guid actorAccountId,
        Guid recipientOrganizationId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (recipientOrganizationId == Guid.Empty)
        {
            return Result.Failure<ClaimListResponse>(
                new Error("claims.invalid_identifiers", "RecipientOrganizationId is required."));
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(recipientOrganizationId, actorAccountId, cancellationToken);
        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            return Result.Failure<ClaimListResponse>(MapRecipientAccessError(access));
        }

        var (normalizedPage, normalizedSize) = NormalizePaging(page, pageSize);
        var (items, totalCount) = await queryRepository.ListByRecipientOrganizationAsync(
            recipientOrganizationId,
            status,
            normalizedPage,
            normalizedSize,
            cancellationToken);

        return Result.Success(new ClaimListResponse(
            items.Select(c => ClaimService.ToResponse(c)).ToList(),
            normalizedPage,
            normalizedSize,
            totalCount));
    }

    public async Task<Result<ClaimListResponse>> ListDonorClaimsAsync(
        Guid actorAccountId,
        Guid donorOrganizationId,
        Guid? offerId,
        ClaimStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (donorOrganizationId == Guid.Empty)
        {
            return Result.Failure<ClaimListResponse>(
                new Error("claims.invalid_identifiers", "DonorOrganizationId is required."));
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<ClaimListResponse>(MapDonorAccessError(access));
        }

        var (normalizedPage, normalizedSize) = NormalizePaging(page, pageSize);
        var (items, totalCount) = await queryRepository.ListByDonorOrganizationAsync(
            donorOrganizationId,
            offerId,
            status,
            normalizedPage,
            normalizedSize,
            cancellationToken);

        return Result.Success(new ClaimListResponse(
            items.Select(c => ClaimService.ToResponse(c)).ToList(),
            normalizedPage,
            normalizedSize,
            totalCount));
    }

    public async Task<Result<ClaimResponse>> GetClaimByIdAsync(
        Guid actorAccountId,
        Guid claimId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (claimId == Guid.Empty)
        {
            return Result.Failure<ClaimResponse>(
                new Error("claims.invalid_identifiers", "ClaimId is required."));
        }

        var claim = await queryRepository.FindByIdAsync(claimId, cancellationToken);
        if (claim is null)
        {
            return Result.Failure<ClaimResponse>(
                new Error("claims.not_found", "Claim was not found."));
        }

        if (!isAdministrator)
        {
            var recipientAccess = await recipientGuard.CheckDiscoveryAccessAsync(
                claim.RecipientOrganizationId,
                actorAccountId,
                cancellationToken);

            if (recipientAccess.Status != RecipientDiscoveryAccessStatus.Allowed)
            {
                var donorAccess = await donorGuard.CheckDraftAccessAsync(
                    claim.DonorOrganizationId,
                    actorAccountId,
                    cancellationToken);

                if (donorAccess.Status != DonorOfferAccessStatus.Allowed)
                {
                    return Result.Failure<ClaimResponse>(
                        new Error("claims.forbidden", "You do not have permission to view this claim."));
                }
            }
        }

        return Result.Success(ClaimService.ToResponse(claim));
    }

    public async Task<Result<ClaimPrivatePickupDetailsResponse>> GetPrivatePickupDetailsAsync(
        Guid actorAccountId,
        Guid claimId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (claimId == Guid.Empty)
        {
            return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                new Error("claims.invalid_identifiers", "ClaimId is required."));
        }

        var claim = await queryRepository.FindByIdAsync(claimId, cancellationToken);
        if (claim is null)
        {
            return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                new Error("claims.not_found", "Claim was not found."));
        }

        if (!isAdministrator)
        {
            var recipientAccess = await recipientGuard.CheckDiscoveryAccessAsync(
                claim.RecipientOrganizationId,
                actorAccountId,
                cancellationToken);

            if (recipientAccess.Status == RecipientDiscoveryAccessStatus.Allowed)
            {
                if (claim.Status is not (ClaimStatus.Accepted or ClaimStatus.PickupInProgress))
                {
                    return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                        new Error(
                            "claims.pickup_details_not_authorized",
                            $"Private pickup details are only available for accepted claims (current status: '{claim.Status}')."));
                }

                var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
                if (now >= claim.PickupDeadlineUtc)
                {
                    return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                        new Error(
                            "claims.pickup_details_expired",
                            "Private pickup details are no longer available because the pickup deadline has passed."));
                }
            }
            else
            {
                var donorAccess = await donorGuard.CheckDraftAccessAsync(
                    claim.DonorOrganizationId,
                    actorAccountId,
                    cancellationToken);

                if (donorAccess.Status != DonorOfferAccessStatus.Allowed)
                {
                    return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                        new Error("claims.forbidden", "You do not have permission to view private pickup details for this claim."));
                }
            }
        }

        if (pickupReader is null)
        {
            throw new InvalidOperationException("IOfferPrivatePickupReader is not configured.");
        }

        var details = await pickupReader.GetPrivatePickupDetailsAsync(claim.OfferId, cancellationToken);
        if (details is null)
        {
            return Result.Failure<ClaimPrivatePickupDetailsResponse>(
                new Error("offers.not_found", "Offer pickup details were not found."));
        }

        return Result.Success(new ClaimPrivatePickupDetailsResponse(
            claim.Id,
            claim.OfferId,
            claim.Status,
            details.PickupAddress,
            details.PickupCity,
            details.PickupDistrict,
            details.Latitude,
            details.Longitude,
            details.PickupWindowStartUtc,
            details.PickupWindowEndUtc,
            details.HandlingNotes));
    }

    private static (int Page, int PageSize) NormalizePaging(int page, int pageSize)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        return (normalizedPage, normalizedSize);
    }

    private static Error MapRecipientAccessError(RecipientDiscoveryAccessResult access)
        => access.Status switch
        {
            RecipientDiscoveryAccessStatus.OrganizationNotFound => new Error(
                "claims.organization_not_found",
                access.FailureReason ?? "Recipient organization was not found."),
            RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended => new Error(
                "claims.recipient_not_verified_or_suspended",
                access.FailureReason ?? "Recipient organization must be verified and active."),
            _ => new Error(
                "claims.forbidden",
                access.FailureReason ?? "You do not have permission to access claims for this recipient organization.")
        };

    private static Error MapDonorAccessError(DonorOfferAccessResult access)
        => access.Status switch
        {
            DonorOfferAccessStatus.OrganizationNotFound => new Error(
                "claims.organization_not_found",
                access.FailureReason ?? "Donor organization was not found."),
            _ => new Error(
                "claims.forbidden",
                access.FailureReason ?? "You do not have permission to access claims for this donor organization.")
        };
}
