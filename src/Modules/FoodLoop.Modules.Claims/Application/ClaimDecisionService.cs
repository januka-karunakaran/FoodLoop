using System.Text.Json;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Claims.Application;

public sealed record RejectClaimRequest(string Reason);

public interface IClaimDecisionService
{
    Task<Result<ClaimResponse>> ApproveClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        CancellationToken cancellationToken);

    Task<Result<ClaimResponse>> RejectClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        string reason,
        CancellationToken cancellationToken);
}

/// <summary>
/// Orchestrates donor ownership checks and atomic claim approval/rejection transitions.
/// </summary>
public sealed class ClaimDecisionService(
    IClaimDecisionRepository decisionRepository,
    IDonorOrganizationGuard donorGuard,
    IOfferInventoryReservationStore reservationStore,
    TimeProvider timeProvider) : IClaimDecisionService
{
    public Task<Result<ClaimResponse>> ApproveClaimAsync(
        Guid actorAccountId,
        Guid claimId,
        CancellationToken cancellationToken)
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

                var now = timeProvider.GetUtcNow();
                var prevStatus = claim.Status;
                var acceptResult = claim.Accept(reservation, actorAccountId, now);
                if (acceptResult.IsFailure)
                {
                    return Result.Failure<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                        acceptResult.Error);
                }

                var audit = ClaimAuditRecord.Create(
                    claim.Id,
                    claim.OfferId,
                    actorAccountId,
                    "ClaimAccepted",
                    prevStatus,
                    ClaimStatus.Accepted,
                    claim.ClaimedQuantity,
                    $"Donor approved claim {claim.Id:N}.",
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
                        acceptedAtUtc = claim.AcceptedAtUtc
                    }),
                    now);

                return Result.Success<(ClaimResponse, ClaimAuditRecord, ClaimOutboxEvent, Func<Task<Result>>?)>(
                    (ClaimService.ToResponse(claim), audit, outbox, null));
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
