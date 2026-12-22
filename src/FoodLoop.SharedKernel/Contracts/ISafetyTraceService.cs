namespace FoodLoop.SharedKernel.Contracts;

public enum SafetyTraceEventType
{
    OfferTraceRegistered = 1,
    ClaimLinked = 2,
    CollectionLinked = 3
}

public sealed record SafetyTraceEventDto(
    Guid Id,
    SafetyTraceEventType EventType,
    Guid? ActorAccountId,
    Guid ReferenceId,
    DateTimeOffset OccurredAtUtc);

public sealed record OfferTraceLinkDto(
    Guid Id,
    string TraceCode,
    Guid OfferId,
    Guid DonorOrganizationId,
    string? DonorBatchReference,
    Guid? ClaimId,
    Guid? CollectionId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ClaimLinkedAtUtc,
    DateTimeOffset? CollectionLinkedAtUtc,
    IReadOnlyList<SafetyTraceEventDto> Events);

/// <summary>
/// Cross-module traceability linkage contract for donor offers, claims, and collections.
/// Only verified, explicitly recorded events are persisted; missing stages are never invented.
/// </summary>
public interface ISafetyTraceService
{
    Task<Result<OfferTraceLinkDto>> RegisterOfferTraceAsync(
        Guid offerId,
        Guid donorOrganizationId,
        Guid actorAccountId,
        string? donorBatchReference,
        CancellationToken cancellationToken);

    Task<Result<OfferTraceLinkDto>> LinkClaimAsync(
        Guid offerId,
        Guid claimId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<OfferTraceLinkDto>> LinkCollectionAsync(
        Guid offerId,
        Guid collectionId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<OfferTraceLinkDto>> GetByOfferIdAsync(
        Guid offerId,
        CancellationToken cancellationToken);
}
