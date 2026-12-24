using System.Text.Json;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Claims.Application;

public sealed record ApproveClaimRequest(decimal? ApprovedQuantity = null);

public sealed record RejectClaimRequest(string Reason);

public sealed record CancelClaimRequest(string Reason);

public interface IClaimDecisionService
{
    Task<Result<ClaimResponse>> ApproveClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        CancellationToken cancellationToken,
        decimal? approvedQuantity = null);

    Task<Result<ClaimResponse>> RejectClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        string reason,
        CancellationToken cancellationToken);

    Task<Result<ClaimResponse>> CancelClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        string reason,
        CancellationToken cancellationToken);
}

/// <summary>
/// Orchestrates donor ownership checks and atomic claim approval/rejection/cancellation transitions.
/// </summary>
public sealed class ClaimDecisionService(
    IClaimDecisionRepository decisionRepository,
    IDonorOrganizationGuard donorGuard,
    IOfferInventoryReservationStore reservationStore,
    TimeProvider timeProvider,
    IOptions<ClaimOptions>? options = null,
    IRecipientOrganizationGuard? recipientGuard = null) : IClaimDecisionService
{
    public Task<Result<ClaimResponse>> ApproveClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        CancellationToken cancellationToken,
        decimal? approvedQuantity = null)
    {
        if (claimId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<ClaimResponse>(
                new Error("claims.invalid_identifiers", "ClaimId is required.")));
        }

        return decisionRepository.ExecuteDecisionAsync<ClaimResponse>(
            claimId,
            async (claim, reservation, ct) =>
            {
                var access = await donorGuard.CheckDraftAccessAsync(claim.DonorOrganizationId, actorAccountId, ct);
                if (access.Status != DonorOfferAccessStatus.Allowed)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        MapDonorAccessError(access));
                }

                if (approvedQuantity.HasValue && approvedQuantity.Value < claim.ClaimedQuantity && !(options?.Value.AllowPartialApproval ?? true))
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        new Error("claims.partial_approval_disabled", "Partial claim approval is disabled by policy."));
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = claim.Status;
                var acceptResult = claim.AcceptWithPartial(reservation, actorAccountId, now, approvedQuantity);
                if (acceptResult.IsFailure)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        acceptResult.Error);
                }

                var excessQuantity = acceptResult.Value;
                var eventType = excessQuantity > 0m ? "ClaimPartiallyAccepted" : "ClaimAccepted";

                var audit = ClaimAuditRecord.Create(
                    claim.Id,
                    claim.OfferId,
                    actorAccountId,
                    eventType,
                    prevStatus,
                    ClaimStatus.Accepted,
                    claim.ClaimedQuantity,
                    excessQuantity > 0m
                        ? $"Donor partially approved claim {claim.Id:N} for {claim.ClaimedQuantity} {claim.UnitCode} (released excess {excessQuantity})."
                        : $"Donor approved claim {claim.Id:N}.",
                    now);

                var outbox = ClaimOutboxEvent.Create(
                    claim.Id,
                    claim.OfferId,
                    "ClaimAccepted",
                    JsonSerializer.Serialize(new
                    {
                        claimId = claim.Id,
                        offerId = claim.OfferId,
                        donorOrganizationId = claim.DonorOrganizationId,
                        recipientOrganizationId = claim.RecipientOrganizationId,
                        acceptedQuantity = claim.ClaimedQuantity,
                        releasedExcessQuantity = excessQuantity,
                        acceptedAtUtc = claim.AcceptedAtUtc
                    }),
                    now);

                Func<Task<Result>>? releaseExcess = excessQuantity > 0m
                    ? async () =>
                    {
                        var rel = await reservationStore.ReleaseWithRowLockAsync(
                            claim.OfferId,
                            excessQuantity,
                            actorAccountId,
                            now,
                            ct);

                        return rel.IsFailure ? Result.Failure(rel.Error) : Result.Success();
                    }
                    : null;

                return Result.Success<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                    (ClaimService.ToResponse(claim), audit, outbox, releaseExcess));
            },
            cancellationToken);
    }

    public Task<Result<ClaimResponse>> RejectClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        string reason,
        CancellationToken cancellationToken)
    {
        if (claimId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<ClaimResponse>(
                new Error("claims.invalid_identifiers", "ClaimId is required.")));
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > Claim.MaxCancellationReasonLength)
        {
            return Task.FromResult(Result.Failure<ClaimResponse>(
                new Error(
                    "claims.invalid_reason",
                    $"Rejection reason is required and must not exceed {Claim.MaxCancellationReasonLength} characters.")));
        }

        return decisionRepository.ExecuteDecisionAsync<ClaimResponse>(
            claimId,
            async (claim, reservation, ct) =>
            {
                var access = await donorGuard.CheckDraftAccessAsync(claim.DonorOrganizationId, actorAccountId, ct);
                if (access.Status != DonorOfferAccessStatus.Allowed)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        MapDonorAccessError(access));
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = claim.Status;
                var rejectResult = claim.Reject(reservation, reason, actorAccountId, now);
                if (rejectResult.IsFailure)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        rejectResult.Error);
                }

                var audit = ClaimAuditRecord.Create(
                    claim.Id,
                    claim.OfferId,
                    actorAccountId,
                    "ClaimRejected",
                    prevStatus,
                    ClaimStatus.Rejected,
                    claim.ClaimedQuantity,
                    $"Donor rejected claim {claim.Id:N}: {claim.RejectionReason}",
                    now);

                var outbox = ClaimOutboxEvent.Create(
                    claim.Id,
                    claim.OfferId,
                    "ClaimRejected",
                    JsonSerializer.Serialize(new
                    {
                        claimId = claim.Id,
                        offerId = claim.OfferId,
                        donorOrganizationId = claim.DonorOrganizationId,
                        recipientOrganizationId = claim.RecipientOrganizationId,
                        reason = claim.RejectionReason,
                        rejectedAtUtc = claim.RejectedAtUtc
                    }),
                    now);

                Func<Task<Result>> releaseOfferInventory = async () =>
                {
                    var rel = await reservationStore.ReleaseWithRowLockAsync(
                        claim.OfferId,
                        claim.ClaimedQuantity,
                        actorAccountId,
                        now,
                        ct);

                    return rel.IsFailure ? Result.Failure(rel.Error) : Result.Success();
                };

                return Result.Success<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                    (ClaimService.ToResponse(claim), audit, outbox, releaseOfferInventory));
            },
            cancellationToken);
    }

    public Task<Result<ClaimResponse>> CancelClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        string reason,
        CancellationToken cancellationToken)
    {
        if (claimId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<ClaimResponse>(
                new Error("claims.invalid_identifiers", "ClaimId is required.")));
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > Claim.MaxCancellationReasonLength)
        {
            return Task.FromResult(Result.Failure<ClaimResponse>(
                new Error(
                    "claims.invalid_reason",
                    $"Cancellation reason is required and must not exceed {Claim.MaxCancellationReasonLength} characters.")));
        }

        return decisionRepository.ExecuteDecisionAsync<ClaimResponse>(
            claimId,
            async (claim, reservation, ct) =>
            {
                var byDonor = false;
                var authorized = false;

                if (recipientGuard is not null)
                {
                    var recAccess = await recipientGuard.CheckDiscoveryAccessAsync(claim.RecipientOrganizationId, actorAccountId, ct);
                    if (recAccess.Status == RecipientDiscoveryAccessStatus.Allowed)
                    {
                        authorized = true;
                        byDonor = false;
                    }
                }

                if (!authorized)
                {
                    var donorAccess = await donorGuard.CheckDraftAccessAsync(claim.DonorOrganizationId, actorAccountId, ct);
                    if (donorAccess.Status == DonorOfferAccessStatus.Allowed)
                    {
                        authorized = true;
                        byDonor = true;
                    }
                }

                if (!authorized)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        new Error("claims.forbidden", "Only the owning recipient or donor organization can cancel this claim."));
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = claim.Status;
                var cancelResult = claim.Cancel(reservation, byDonor, reason, actorAccountId, now);
                if (cancelResult.IsFailure)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        cancelResult.Error);
                }

                var audit = ClaimAuditRecord.Create(
                    claim.Id,
                    claim.OfferId,
                    actorAccountId,
                    byDonor ? "ClaimCancelledByDonor" : "ClaimCancelledByRecipient",
                    prevStatus,
                    claim.Status,
                    claim.ClaimedQuantity,
                    $"Claim {claim.Id:N} cancelled by {(byDonor ? "donor" : "recipient")}: {claim.CancellationReason}",
                    now);

                var outbox = ClaimOutboxEvent.Create(
                    claim.Id,
                    claim.OfferId,
                    "ClaimCancelled",
                    JsonSerializer.Serialize(new
                    {
                        claimId = claim.Id,
                        offerId = claim.OfferId,
                        donorOrganizationId = claim.DonorOrganizationId,
                        recipientOrganizationId = claim.RecipientOrganizationId,
                        cancelledByDonor = byDonor,
                        reason = claim.CancellationReason,
                        cancelledAtUtc = claim.CancelledAtUtc
                    }),
                    now);

                Func<Task<Result>> releaseOfferInventory = async () =>
                {
                    var rel = await reservationStore.ReleaseWithRowLockAsync(
                        claim.OfferId,
                        claim.ClaimedQuantity,
                        actorAccountId,
                        now,
                        ct);

                    return rel.IsFailure ? Result.Failure(rel.Error) : Result.Success();
                };

                return Result.Success<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                    (ClaimService.ToResponse(claim), audit, outbox, releaseOfferInventory));
            },
            cancellationToken);
    }

    private static Error MapDonorAccessError(DonorOfferAccessResult access)
        => access.Status switch
        {
            DonorOfferAccessStatus.OrganizationNotFound => new Error(
                "claims.organization_not_found",
                access.FailureReason ?? "Donor organization was not found."),
            _ => new Error(
                "claims.forbidden",
                access.FailureReason ?? "Only members of the owning donor organization can approve or reject this claim.")
        };
}
