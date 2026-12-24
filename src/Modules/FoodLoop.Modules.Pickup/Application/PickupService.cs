using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Pickup.Application;

public sealed record InitializePickupRequest(
    Guid ClaimId,
    DateTimeOffset? ScheduledStartUtc = null,
    DateTimeOffset? ScheduledEndUtc = null);

public sealed record PickupResponse(
    Guid Id,
    Guid ClaimId,
    Guid OfferId,
    Guid DonorOrganizationId,
    Guid RecipientOrganizationId,
    PickupStatus Status,
    decimal ExpectedQuantity,
    decimal? ActualCollectedQuantity,
    string UnitCode,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    Guid? AssignedCollectorAccountId,
    DateTimeOffset CreatedAtUtc);

public interface IPickupService
{
    Task<Result<PickupResponse>> InitializePickupAsync(
        Guid actorAccountId,
        InitializePickupRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Orchestrates pickup initialization linked strictly to accepted claims.
/// </summary>
public sealed class PickupService(
    IAcceptedClaimPickupReader claimReader,
    IPickupRepository repository,
    TimeProvider timeProvider) : IPickupService
{
    public async Task<Result<PickupResponse>> InitializePickupAsync(
        Guid actorAccountId,
        InitializePickupRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ClaimId == Guid.Empty)
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "ClaimId is required."));
        }

        var claim = await claimReader.GetClaimForPickupAsync(request.ClaimId, cancellationToken);
        if (claim is null)
        {
            return Result.Failure<PickupResponse>(
                new Error("claims.not_found", "Claim was not found."));
        }

        if (!claim.IsAccepted)
        {
            return Result.Failure<PickupResponse>(new Error(
                "pickup.claim_not_accepted",
                $"Pickup can only be initialized for an accepted claim (current status: '{claim.CurrentStatus}')."));
        }

        var existing = await repository.FindByClaimIdAsync(request.ClaimId, cancellationToken);
        if (existing is not null)
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.already_exists", "A pickup record already exists for this claim."));
        }

        var now = timeProvider.GetUtcNow();
        var start = request.ScheduledStartUtc ?? now;
        var end = request.ScheduledEndUtc ?? claim.PickupDeadlineUtc;

        if (end <= start || end > claim.PickupDeadlineUtc)
        {
            return Result.Failure<PickupResponse>(new Error(
                "pickup.invalid_window",
                "Pickup window must have end after start and cannot exceed the claim pickup deadline."));
        }

        var pickup = PickupCollection.CreateScheduled(
            claim.ClaimId,
            claim.OfferId,
            claim.DonorOrganizationId,
            claim.RecipientOrganizationId,
            claim.ClaimedQuantity,
            claim.UnitCode,
            start,
            end,
            now);

        var audit = PickupAuditRecord.Create(
            pickup.Id,
            claim.ClaimId,
            actorAccountId,
            "PickupScheduled",
            null,
            PickupStatus.Scheduled,
            $"Initialized pickup for accepted claim {claim.ClaimId:N}.",
            now);

        var saveResult = await repository.CreateAsync(pickup, audit, cancellationToken);
        if (saveResult.IsFailure)
        {
            return Result.Failure<PickupResponse>(saveResult.Error);
        }

        return Result.Success(ToResponse(pickup));
    }

    internal static PickupResponse ToResponse(PickupCollection pickup)
        => new(
            pickup.Id,
            pickup.ClaimId,
            pickup.OfferId,
            pickup.DonorOrganizationId,
            pickup.RecipientOrganizationId,
            pickup.Status,
            pickup.ExpectedQuantity,
            pickup.ActualCollectedQuantity,
            pickup.UnitCode,
            pickup.ScheduledStartUtc,
            pickup.ScheduledEndUtc,
            pickup.AssignedCollectorAccountId,
            pickup.CreatedAtUtc);
}
