using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Pickup.Application;

public sealed record InitializePickupRequest(
    Guid ClaimId,
    DateTimeOffset? ScheduledStartUtc = null,
    DateTimeOffset? ScheduledEndUtc = null);

public sealed record ReschedulePickupWindowRequest(
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc);

public sealed record AssignCollectorRequest(Guid CollectorAccountId);

public sealed record IssuePickupCodeResponse(
    Guid PickupId,
    string Code,
    DateTimeOffset ExpiresAtUtc);

public sealed record VerifyPickupCodeRequest(string Code);

public sealed record RecordCollectedQuantityRequest(
    decimal ActualCollectedQuantity,
    string? PartialCollectionReason = null);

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
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DonorConfirmedAtUtc = null,
    DateTimeOffset? RecipientConfirmedAtUtc = null,
    string? PartialCollectionReason = null);

public interface IPickupService
{
    Task<Result<PickupResponse>> InitializePickupAsync(
        Guid actorAccountId,
        InitializePickupRequest request,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> ReschedulePickupWindowAsync(
        Guid actorAccountId,
        Guid pickupId,
        ReschedulePickupWindowRequest request,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> AssignCollectorAsync(
        Guid actorAccountId,
        Guid pickupId,
        AssignCollectorRequest request,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> MarkEnRouteAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> MarkArrivedAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<IssuePickupCodeResponse>> IssuePickupCodeAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> VerifyPickupCodeAsync(
        Guid actorAccountId,
        Guid pickupId,
        VerifyPickupCodeRequest request,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> ConfirmDonorHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> ConfirmRecipientHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> RecordCollectedQuantityAsync(
        Guid actorAccountId,
        Guid pickupId,
        RecordCollectedQuantityRequest request,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> CompleteHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken);

    Task<Result<PickupResponse>> GetPickupByIdAsync(
        Guid actorAccountId,
        Guid pickupId,
        bool isAdministrator,
        CancellationToken cancellationToken);
}

/// <summary>
/// Orchestrates pickup initialization, window scheduling/rescheduling, and scoped pickup queries.
/// </summary>
public sealed class PickupService(
    IAcceptedClaimPickupReader claimReader,
    IPickupRepository repository,
    TimeProvider timeProvider,
    IRecipientOrganizationGuard? recipientGuard = null,
    IDonorOrganizationGuard? donorGuard = null,
    IPickupCompletionCoordinator? completionCoordinator = null,
    ISafetyTraceService? safetyTraceService = null) : IPickupService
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

        if (!await IsAuthorizedPartyAsync(actorAccountId, claim.RecipientOrganizationId, claim.DonorOrganizationId, cancellationToken))
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.forbidden", "Only the owning recipient or donor organization can schedule pickup."));
        }

        var now = timeProvider.GetUtcNow();
        if (claim.PickupDeadlineUtc <= now)
        {
            return Result.Failure<PickupResponse>(new Error(
                "pickup.claim_expired",
                "Claim pickup deadline has already elapsed."));
        }

        var existing = await repository.FindByClaimIdAsync(request.ClaimId, cancellationToken);
        if (existing is not null)
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.already_exists", "A pickup record already exists for this claim."));
        }

        var start = request.ScheduledStartUtc ?? now;
        var end = request.ScheduledEndUtc ?? claim.PickupDeadlineUtc;

        if (start < now.AddMinutes(-1) || end <= start || end > claim.PickupDeadlineUtc)
        {
            return Result.Failure<PickupResponse>(new Error(
                "pickup.invalid_window",
                "Pickup window must not start in the past, must end after start, and cannot exceed the claim pickup deadline."));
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

    public Task<Result<PickupResponse>> ReschedulePickupWindowAsync(
        Guid actorAccountId,
        Guid pickupId,
        ReschedulePickupWindowRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (!await IsAuthorizedPartyAsync(actorAccountId, pickup.RecipientOrganizationId, pickup.DonorOrganizationId, ct))
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.forbidden", "Only the owning recipient or donor organization can reschedule pickup."));
                }

                var now = timeProvider.GetUtcNow();
                var claim = await claimReader.GetClaimForPickupAsync(pickup.ClaimId, ct);
                if (claim is null || !claim.IsAccepted)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.claim_not_accepted", "Linked claim is no longer in Accepted status."));
                }

                if (claim.PickupDeadlineUtc <= now)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.claim_expired", "Claim pickup deadline has already elapsed."));
                }

                if (request.ScheduledStartUtc < now || request.ScheduledEndUtc <= request.ScheduledStartUtc || request.ScheduledEndUtc > claim.PickupDeadlineUtc)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(new Error(
                        "pickup.invalid_window",
                        "Rescheduled window must not start in the past, must end after start, and cannot exceed the claim pickup deadline."));
                }

                var reschedule = pickup.RescheduleWindow(request.ScheduledStartUtc, request.ScheduledEndUtc, now);
                if (reschedule.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(reschedule.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "PickupWindowRescheduled",
                    pickup.Status,
                    pickup.Status,
                    $"Rescheduled pickup window to {request.ScheduledStartUtc:O}..{request.ScheduledEndUtc:O}.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> AssignCollectorAsync(
        Guid actorAccountId,
        Guid pickupId,
        AssignCollectorRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (pickupId == Guid.Empty || request.CollectorAccountId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId and CollectorAccountId are required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (recipientGuard is not null)
                {
                    var callerAccess = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, actorAccountId, ct);
                    if (callerAccess.Status != RecipientDiscoveryAccessStatus.Allowed)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                            new Error("pickup.forbidden", "Only active members of the recipient organization can assign a collector."));
                    }

                    var collectorAccess = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, request.CollectorAccountId, ct);
                    if (collectorAccess.Status != RecipientDiscoveryAccessStatus.Allowed)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                            new Error("pickup.invalid_collector", "Assigned collector must be an active member of the recipient organization."));
                    }
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = pickup.Status;
                var assignResult = pickup.AssignCollector(request.CollectorAccountId, now);
                if (assignResult.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(assignResult.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "CollectorAssigned",
                    prevStatus,
                    pickup.Status,
                    $"Assigned collector {request.CollectorAccountId:N} to pickup.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> MarkEnRouteAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
        => ExecuteCollectorTransitAsync(actorAccountId, pickupId, isArrival: false, cancellationToken);

    public Task<Result<PickupResponse>> MarkArrivedAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
        => ExecuteCollectorTransitAsync(actorAccountId, pickupId, isArrival: true, cancellationToken);

    private Task<Result<PickupResponse>> ExecuteCollectorTransitAsync(
        Guid actorAccountId,
        Guid pickupId,
        bool isArrival,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (!pickup.AssignedCollectorAccountId.HasValue || pickup.AssignedCollectorAccountId.Value != actorAccountId)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.forbidden", "Only the assigned collector can update transit status."));
                }

                if (recipientGuard is not null)
                {
                    var access = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, actorAccountId, ct);
                    if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                            new Error("pickup.forbidden", "Collector membership is no longer active."));
                    }
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = pickup.Status;
                var transition = isArrival ? pickup.MarkArrived(now) : pickup.MarkEnRoute(now);
                if (transition.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(transition.Error);
                }

                var eventType = isArrival ? "CollectorArrived" : "CollectorEnRoute";
                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    eventType,
                    prevStatus,
                    pickup.Status,
                    $"Collector {actorAccountId:N} marked pickup {pickup.Status}.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<IssuePickupCodeResponse>> IssuePickupCodeAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<IssuePickupCodeResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<IssuePickupCodeResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (recipientGuard is not null)
                {
                    var access = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, actorAccountId, ct);
                    if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
                    {
                        return Result.Failure<(IssuePickupCodeResponse, PickupAuditRecord)>(
                            new Error("pickup.forbidden", "Only active members of the recipient organization can issue a pickup code."));
                    }
                }

                var now = timeProvider.GetUtcNow();
                var defaultExpiry = now.AddMinutes(PickupCollection.DefaultCodeTtlMinutes);
                var expiresAt = pickup.ScheduledEndUtc > now && pickup.ScheduledEndUtc < defaultExpiry
                    ? pickup.ScheduledEndUtc
                    : defaultExpiry;

                var code = PickupCodeGenerator.GenerateCode();
                var hash = PickupCodeGenerator.HashCode(pickup.Id, code);
                var issueResult = pickup.IssuePickupCode(hash, expiresAt, now);
                if (issueResult.IsFailure)
                {
                    return Result.Failure<(IssuePickupCodeResponse, PickupAuditRecord)>(issueResult.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "PickupCodeIssued",
                    pickup.Status,
                    pickup.Status,
                    $"Issued pickup verification code expiring at {expiresAt:O}.",
                    now);

                return Result.Success((new IssuePickupCodeResponse(pickup.Id, code, expiresAt), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> VerifyPickupCodeAsync(
        Guid actorAccountId,
        Guid pickupId,
        VerifyPickupCodeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (pickupId == Guid.Empty || string.IsNullOrWhiteSpace(request.Code))
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId and verification code are required.")));
        }

        return repository.ExecuteWithRowLockCommitAuditAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (donorGuard is not null)
                {
                    var access = await donorGuard.CheckDraftAccessAsync(pickup.DonorOrganizationId, actorAccountId, ct);
                    if (access.Status != DonorOfferAccessStatus.Allowed)
                    {
                        return (Result.Failure<PickupResponse>(
                            new Error("pickup.forbidden", "Only active members of the donor organization can verify a pickup code.")),
                            null);
                    }
                }

                var now = timeProvider.GetUtcNow();
                var presentedHash = PickupCodeGenerator.HashCode(pickup.Id, request.Code.Trim());
                var verifyResult = pickup.VerifyPickupCodeHash(presentedHash, PickupCodeGenerator.FixedTimeEquals, now);
                if (verifyResult.IsFailure)
                {
                    var failedAudit = PickupAuditRecord.Create(
                        pickup.Id,
                        pickup.ClaimId,
                        actorAccountId,
                        "PickupCodeVerificationFailed",
                        pickup.Status,
                        pickup.Status,
                        $"Pickup code verification failed ({verifyResult.Error.Code}).",
                        now);

                    return (Result.Failure<PickupResponse>(verifyResult.Error), failedAudit);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "PickupCodeVerified",
                    pickup.Status,
                    pickup.Status,
                    "Pickup verification code verified and consumed.",
                    now);

                return (Result.Success(ToResponse(pickup)), audit);
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> ConfirmDonorHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (donorGuard is not null)
                {
                    var access = await donorGuard.CheckDraftAccessAsync(pickup.DonorOrganizationId, actorAccountId, ct);
                    if (access.Status != DonorOfferAccessStatus.Allowed)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                            new Error("pickup.forbidden", "Only active members of the donor organization can confirm donor handover."));
                    }
                }

                var now = timeProvider.GetUtcNow();
                var confirmResult = pickup.ConfirmHandoverByDonor(now);
                if (confirmResult.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(confirmResult.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "DonorHandoverConfirmed",
                    pickup.Status,
                    pickup.Status,
                    $"Donor member {actorAccountId:N} confirmed handover.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> ConfirmRecipientHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (recipientGuard is not null)
                {
                    var access = await recipientGuard.CheckDiscoveryAccessAsync(pickup.RecipientOrganizationId, actorAccountId, ct);
                    if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                            new Error("pickup.forbidden", "Only active members of the recipient organization can confirm recipient handover."));
                    }
                }

                var now = timeProvider.GetUtcNow();
                var confirmResult = pickup.ConfirmHandoverByRecipient(now);
                if (confirmResult.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(confirmResult.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "RecipientHandoverConfirmed",
                    pickup.Status,
                    pickup.Status,
                    $"Recipient member {actorAccountId:N} confirmed handover.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> RecordCollectedQuantityAsync(
        Guid actorAccountId,
        Guid pickupId,
        RecordCollectedQuantityRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (!await IsAuthorizedPartyAsync(actorAccountId, pickup.RecipientOrganizationId, pickup.DonorOrganizationId, ct))
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.forbidden", "Only active members of the donor or recipient organization can record collected quantity."));
                }

                var now = timeProvider.GetUtcNow();
                var recordResult = pickup.RecordCollectedQuantity(
                    request.ActualCollectedQuantity,
                    request.PartialCollectionReason,
                    now);

                if (recordResult.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(recordResult.Error);
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "CollectedQuantityRecorded",
                    pickup.Status,
                    pickup.Status,
                    $"Recorded collected quantity {request.ActualCollectedQuantity} of {pickup.ExpectedQuantity} {pickup.UnitCode}.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public Task<Result<PickupResponse>> CompleteHandoverAsync(
        Guid actorAccountId,
        Guid pickupId,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Task.FromResult(Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required.")));
        }

        return repository.ExecuteWithRowLockAsync<PickupResponse>(
            pickupId,
            async (pickup, ct) =>
            {
                if (!await IsAuthorizedPartyAsync(actorAccountId, pickup.RecipientOrganizationId, pickup.DonorOrganizationId, ct))
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(
                        new Error("pickup.forbidden", "Only active members of the donor or recipient organization can complete handover."));
                }

                var now = timeProvider.GetUtcNow();
                var prevStatus = pickup.Status;
                var completeResult = pickup.CompleteHandover(now);
                if (completeResult.IsFailure)
                {
                    return Result.Failure<(PickupResponse, PickupAuditRecord)>(completeResult.Error);
                }

                if (completionCoordinator is not null)
                {
                    var coordResult = await completionCoordinator.CompleteClaimAndReconcileInventoryAsync(
                        pickup.ClaimId,
                        pickup.OfferId,
                        pickup.Id,
                        pickup.ActualCollectedQuantity!.Value,
                        actorAccountId,
                        now,
                        ct);

                    if (coordResult.IsFailure)
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(coordResult.Error);
                    }
                }

                if (safetyTraceService is not null)
                {
                    var traceResult = await safetyTraceService.LinkCollectionAsync(pickup.OfferId, pickup.Id, actorAccountId, ct);
                    if (traceResult.IsFailure && traceResult.Error.Code == "safety.trace_claim_required_before_collection")
                    {
                        var linkClaimResult = await safetyTraceService.LinkClaimAsync(pickup.OfferId, pickup.ClaimId, actorAccountId, ct);
                        if (linkClaimResult.IsSuccess)
                        {
                            traceResult = await safetyTraceService.LinkCollectionAsync(pickup.OfferId, pickup.Id, actorAccountId, ct);
                        }
                    }

                    if (traceResult.IsFailure && traceResult.Error.Code != "safety.trace_not_found")
                    {
                        return Result.Failure<(PickupResponse, PickupAuditRecord)>(traceResult.Error);
                    }
                }

                var audit = PickupAuditRecord.Create(
                    pickup.Id,
                    pickup.ClaimId,
                    actorAccountId,
                    "HandoverCompleted",
                    prevStatus,
                    pickup.Status,
                    $"Handover completed for {pickup.ActualCollectedQuantity} {pickup.UnitCode}.",
                    now);

                return Result.Success((ToResponse(pickup), audit));
            },
            cancellationToken);
    }

    public async Task<Result<PickupResponse>> GetPickupByIdAsync(
        Guid actorAccountId,
        Guid pickupId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (pickupId == Guid.Empty)
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.invalid_identifiers", "PickupId is required."));
        }

        var pickup = await repository.FindByIdAsync(pickupId, cancellationToken);
        if (pickup is null)
        {
            return Result.Failure<PickupResponse>(new Error("pickup.not_found", "Pickup was not found."));
        }

        if (!isAdministrator
            && !await IsAuthorizedPartyAsync(actorAccountId, pickup.RecipientOrganizationId, pickup.DonorOrganizationId, cancellationToken))
        {
            return Result.Failure<PickupResponse>(
                new Error("pickup.forbidden", "You do not have permission to view this pickup."));
        }

        return Result.Success(ToResponse(pickup));
    }

    private async Task<bool> IsAuthorizedPartyAsync(
        Guid actorAccountId,
        Guid recipientOrganizationId,
        Guid donorOrganizationId,
        CancellationToken cancellationToken)
    {
        if (recipientGuard is null && donorGuard is null)
        {
            return true;
        }

        if (recipientGuard is not null)
        {
            var recAccess = await recipientGuard.CheckDiscoveryAccessAsync(recipientOrganizationId, actorAccountId, cancellationToken);
            if (recAccess.Status == RecipientDiscoveryAccessStatus.Allowed)
            {
                return true;
            }
        }

        if (donorGuard is not null)
        {
            var donorAccess = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
            if (donorAccess.Status == DonorOfferAccessStatus.Allowed)
            {
                return true;
            }
        }

        return false;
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
            pickup.CreatedAtUtc,
            pickup.DonorConfirmedAtUtc,
            pickup.RecipientConfirmedAtUtc,
            pickup.PartialCollectionReason);
}
