using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Safety.Domain;

/// <summary>
/// Records verified traceability identifiers linking a donor offer, claim, and collection without inventing missing events.
/// </summary>
public sealed class OfferTraceLink
{
    public const int MaxTraceCodeLength = 64;
    public const int MaxBatchReferenceLength = 100;

    public Guid Id { get; private set; }
    public string TraceCode { get; private set; } = string.Empty;
    public Guid OfferId { get; private set; }
    public Guid DonorOrganizationId { get; private set; }
    public string? DonorBatchReference { get; private set; }
    public Guid? ClaimId { get; private set; }
    public Guid? CollectionId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ClaimLinkedAtUtc { get; private set; }
    public DateTimeOffset? CollectionLinkedAtUtc { get; private set; }

    private OfferTraceLink()
    {
    }

    public static OfferTraceLink Register(
        Guid offerId,
        Guid donorOrganizationId,
        string? donorBatchReference,
        DateTimeOffset createdAtUtc)
    {
        if (offerId == Guid.Empty)
        {
            throw new ArgumentException("OfferId is required.", nameof(offerId));
        }

        if (donorOrganizationId == Guid.Empty)
        {
            throw new ArgumentException("DonorOrganizationId is required.", nameof(donorOrganizationId));
        }

        var normalizedBatch = string.IsNullOrWhiteSpace(donorBatchReference)
            ? null
            : donorBatchReference.Trim();

        if (normalizedBatch is not null && normalizedBatch.Length > MaxBatchReferenceLength)
        {
            normalizedBatch = normalizedBatch[..MaxBatchReferenceLength];
        }

        var id = Guid.NewGuid();
        var traceCode = $"FL-TRC-{createdAtUtc:yyyy}-{id.ToString("N")[..12].ToUpperInvariant()}";

        return new OfferTraceLink
        {
            Id = id,
            TraceCode = traceCode,
            OfferId = offerId,
            DonorOrganizationId = donorOrganizationId,
            DonorBatchReference = normalizedBatch,
            CreatedAtUtc = createdAtUtc
        };
    }

    public Result LinkClaim(Guid claimId, DateTimeOffset occurredAtUtc)
    {
        if (claimId == Guid.Empty)
        {
            return Result.Failure(new Error("safety.trace_invalid_claim", "ClaimId must be non-empty."));
        }

        if (ClaimId.HasValue)
        {
            if (ClaimId.Value == claimId)
            {
                return Result.Failure(new Error("safety.trace_claim_already_linked", "Claim is already linked to this offer trace."));
            }

            return Result.Failure(new Error("safety.trace_claim_conflict", "Offer trace is already linked to a different claim."));
        }

        ClaimId = claimId;
        ClaimLinkedAtUtc = occurredAtUtc;
        return Result.Success();
    }

    public Result LinkCollection(Guid collectionId, DateTimeOffset occurredAtUtc)
    {
        if (collectionId == Guid.Empty)
        {
            return Result.Failure(new Error("safety.trace_invalid_collection", "CollectionId must be non-empty."));
        }

        if (!ClaimId.HasValue)
        {
            return Result.Failure(new Error("safety.trace_claim_required_before_collection", "A claim must be linked before linking a collection."));
        }

        if (CollectionId.HasValue)
        {
            if (CollectionId.Value == collectionId)
            {
                return Result.Failure(new Error("safety.trace_collection_already_linked", "Collection is already linked to this offer trace."));
            }

            return Result.Failure(new Error("safety.trace_collection_conflict", "Offer trace is already linked to a different collection."));
        }

        CollectionId = collectionId;
        CollectionLinkedAtUtc = occurredAtUtc;
        return Result.Success();
    }
}

/// <summary>
/// Append-only traceability event persisted only when a real donor, claim, or collection linkage occurs.
/// </summary>
public sealed class SafetyTraceEvent
{
    public Guid Id { get; private set; }
    public Guid TraceLinkId { get; private set; }
    public SafetyTraceEventType EventType { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public Guid ReferenceId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private SafetyTraceEvent()
    {
    }

    public static SafetyTraceEvent Create(
        Guid traceLinkId,
        SafetyTraceEventType eventType,
        Guid? actorAccountId,
        Guid referenceId,
        DateTimeOffset occurredAtUtc)
    {
        return new SafetyTraceEvent
        {
            Id = Guid.NewGuid(),
            TraceLinkId = traceLinkId,
            EventType = eventType,
            ActorAccountId = actorAccountId,
            ReferenceId = referenceId,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
