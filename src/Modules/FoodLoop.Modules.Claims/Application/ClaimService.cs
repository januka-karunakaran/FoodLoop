using System.Text.Json;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Claims.Application;

public sealed record CreateClaimRequest(
    Guid OfferId,
    Guid RecipientOrganizationId,
    decimal Quantity,
    string? UnitCode = null,
    DateTimeOffset? RequestedPickupDeadlineUtc = null,
    decimal? RecipientCapacityUnits = null,
    int? ExpectedConcurrencyVersion = null);

public sealed record ClaimResponse(
    Guid Id,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid RecipientOrganizationId,
    Guid ClaimedByAccountId,
    ClaimStatus Status,
    decimal ClaimedQuantity,
    string UnitCode,
    DateTimeOffset PickupDeadlineUtc,
    DateTimeOffset HoldExpiresAtUtc,
    DateTimeOffset CreatedAtUtc,
    bool IsIdempotentReplay = false);

public interface IClaimService
{
    Task<Result<ClaimResponse>> CreateClaimAsync(
        Guid actorAccountId,
        CreateClaimRequest request,
        CancellationToken cancellationToken,
        string? idempotencyKey = null);
}

/// <summary>
/// Orchestrates verified recipient authorization, capacity/deadline validation, and atomic inventory reservation.
/// </summary>
public sealed class ClaimService(
    IRecipientOrganizationGuard recipientGuard,
    IOfferInventoryReservationStore reservationStore,
    IClaimReservationRepository claimRepository,
    IOptions<ClaimOptions> options,
    TimeProvider timeProvider) : IClaimService
{
    public async Task<Result<ClaimResponse>> CreateClaimAsync(
        Guid actorAccountId,
        CreateClaimRequest request,
        CancellationToken cancellationToken,
        string? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalizedKeyResult = ClaimIdempotencyFingerprint.NormalizeKey(idempotencyKey);
        if (normalizedKeyResult.IsFailure)
        {
            return Result.Failure<ClaimResponse>(normalizedKeyResult.Error);
        }

        var normalizedKey = normalizedKeyResult.Value;
        var fingerprint = normalizedKey is null ? null : ClaimIdempotencyFingerprint.Compute(request);

        if (request.OfferId == Guid.Empty || request.RecipientOrganizationId == Guid.Empty)
        {
            return Result.Failure<ClaimResponse>(
                new Error("claims.invalid_identifiers", "OfferId and RecipientOrganizationId are required."));
        }

        if (request.Quantity <= 0m || decimal.Round(request.Quantity, Claim.QuantityScale) != request.Quantity)
        {
            return Result.Failure<ClaimResponse>(
                new Error("claims.invalid_quantity", "Claim quantity must be positive with at most 3 decimal places."));
        }

        if (request.RecipientCapacityUnits.HasValue)
        {
            if (request.RecipientCapacityUnits.Value <= 0m)
            {
                return Result.Failure<ClaimResponse>(
                    new Error("claims.invalid_capacity", "Recipient capacity must be positive."));
            }

            if (request.Quantity > request.RecipientCapacityUnits.Value)
            {
                return Result.Failure<ClaimResponse>(new Error(
                    "claims.exceeds_recipient_capacity",
                    $"Requested quantity {request.Quantity} exceeds recipient capacity {request.RecipientCapacityUnits.Value}."));
            }
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(
            request.RecipientOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            var error = access.Status switch
            {
                RecipientDiscoveryAccessStatus.OrganizationNotFound => new Error("claims.organization_not_found", access.FailureReason ?? "Recipient organization was not found."),
                RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended => new Error("claims.recipient_not_verified_or_suspended", access.FailureReason ?? "Recipient organization must be verified and active to claim offers."),
                _ => new Error("claims.forbidden", access.FailureReason ?? "You do not have permission to claim offers for this organization.")
            };

            return Result.Failure<ClaimResponse>(error);
        }

        if (normalizedKey is not null)
        {
            var existing = await claimRepository.FindByIdempotencyKeyAsync(
                request.RecipientOrganizationId,
                normalizedKey,
                cancellationToken);
            if (existing is not null)
            {
                return ResolveIdempotentMatch(existing, fingerprint!);
            }
        }

        var now = timeProvider.GetUtcNow();
        var allocation = await reservationStore.AllocateWithRowLockAsync(
            request.OfferId,
            request.Quantity,
            request.UnitCode,
            actorAccountId,
            now,
            cancellationToken,
            request.ExpectedConcurrencyVersion);

        if (allocation.IsFailure)
        {
            if (normalizedKey is not null)
            {
                var racedExisting = await claimRepository.FindByIdempotencyKeyAsync(
                    request.RecipientOrganizationId,
                    normalizedKey,
                    cancellationToken);
                if (racedExisting is not null)
                {
                    return ResolveIdempotentMatch(racedExisting, fingerprint!);
                }
            }

            return Result.Failure<ClaimResponse>(allocation.Error);
        }

        var alloc = allocation.Value;
        var pickupDeadline = request.RequestedPickupDeadlineUtc ?? alloc.PickupWindowEndUtc;
        var minDeadline = now.AddMinutes(options.Value.MinLeadTimeBeforePickupEndMinutes);

        if (pickupDeadline <= minDeadline || pickupDeadline > alloc.PickupWindowEndUtc)
        {
            await reservationStore.ReleaseWithRowLockAsync(request.OfferId, request.Quantity, actorAccountId, now, cancellationToken);
            return Result.Failure<ClaimResponse>(new Error(
                "claims.invalid_pickup_deadline",
                "Requested pickup deadline must leave sufficient lead time and cannot exceed the offer pickup window end."));
        }

        var holdExpires = now.AddMinutes(options.Value.DefaultHoldMinutes);
        if (holdExpires > pickupDeadline)
        {
            holdExpires = pickupDeadline;
        }

        var claim = Claim.CreateReserved(
            alloc.OfferId,
            alloc.DonorOrganizationId,
            request.RecipientOrganizationId,
            actorAccountId,
            request.Quantity,
            alloc.UnitCode,
            pickupDeadline,
            holdExpires,
            normalizedKey,
            fingerprint,
            now);

        var reservation = InventoryReservation.CreateActive(
            claim.Id,
            alloc.OfferId,
            request.Quantity,
            alloc.UnitCode,
            holdExpires,
            now);

        var autoAccepted = options.Value.ShouldAutoAccept(request.Quantity);
        if (autoAccepted)
        {
            var acceptResult = claim.Accept(reservation, actorAccountId, now);
            if (acceptResult.IsFailure)
            {
                await reservationStore.ReleaseWithRowLockAsync(request.OfferId, request.Quantity, actorAccountId, now, cancellationToken);
                return Result.Failure<ClaimResponse>(acceptResult.Error);
            }
        }

        var audit = ClaimAuditRecord.Create(
            claim.Id,
            alloc.OfferId,
            actorAccountId,
            autoAccepted ? "ClaimAutoAccepted" : "ClaimReserved",
            autoAccepted ? ClaimStatus.Reserved : null,
            claim.Status,
            request.Quantity,
            autoAccepted
                ? $"Auto-accepted {request.Quantity} {alloc.UnitCode} for recipient {request.RecipientOrganizationId:N}."
                : $"Reserved {request.Quantity} {alloc.UnitCode} for recipient {request.RecipientOrganizationId:N}.",
            now);

        var outbox = ClaimOutboxEvent.Create(
            claim.Id,
            alloc.OfferId,
            autoAccepted ? "ClaimAccepted" : "ClaimReserved",
            JsonSerializer.Serialize(new
            {
                claimId = claim.Id,
                offerId = alloc.OfferId,
                donorOrganizationId = alloc.DonorOrganizationId,
                recipientOrganizationId = request.RecipientOrganizationId,
                quantity = request.Quantity,
                unitCode = alloc.UnitCode,
                holdExpiresAtUtc = holdExpires,
                acceptedAtUtc = claim.AcceptedAtUtc
            }),
            now);

        try
        {
            var saveResult = await claimRepository.SaveNewClaimAtomicAsync(claim, reservation, audit, outbox, null, cancellationToken);
            if (saveResult.IsFailure)
            {
                await reservationStore.ReleaseWithRowLockAsync(request.OfferId, request.Quantity, actorAccountId, now, cancellationToken);

                if (saveResult.Error.Code == "claims.duplicate_idempotency_key" && normalizedKey is not null)
                {
                    var racedExisting = await claimRepository.FindByIdempotencyKeyAsync(
                        request.RecipientOrganizationId,
                        normalizedKey,
                        cancellationToken);
                    if (racedExisting is not null)
                    {
                        return ResolveIdempotentMatch(racedExisting, fingerprint!);
                    }
                }

                return Result.Failure<ClaimResponse>(saveResult.Error);
            }
        }
        catch (Exception)
        {
            await reservationStore.ReleaseWithRowLockAsync(request.OfferId, request.Quantity, actorAccountId, now, cancellationToken);
            throw;
        }

        return Result.Success(ToResponse(claim));
    }

    private static Result<ClaimResponse> ResolveIdempotentMatch(Claim existing, string fingerprint)
    {
        if (!string.Equals(existing.PayloadFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return Result.Failure<ClaimResponse>(new Error(
                "claims.idempotency_conflict",
                "Idempotency-Key was already used with a different claim payload."));
        }

        return Result.Success(ToResponse(existing, isIdempotentReplay: true));
    }

    internal static ClaimResponse ToResponse(Claim claim, bool isIdempotentReplay = false)
        => new(
            claim.Id,
            claim.OfferId,
            claim.DonorOrganizationId,
            claim.RecipientOrganizationId,
            claim.ClaimedByAccountId,
            claim.Status,
            claim.ClaimedQuantity,
            claim.UnitCode,
            claim.PickupDeadlineUtc,
            claim.HoldExpiresAtUtc,
            claim.CreatedAtUtc,
            isIdempotentReplay);
}
