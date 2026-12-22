using FoodLoop.Modules.Safety.Domain;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Safety.Application;

/// <summary>
/// Manages verified donor, claim, and collection trace linkage without inventing missing events.
/// </summary>
public sealed class SafetyTraceService(
    SafetyDbContext dbContext,
    TimeProvider timeProvider) : ISafetyTraceService
{
    public async Task<Result<OfferTraceLinkDto>> RegisterOfferTraceAsync(
        Guid offerId,
        Guid donorOrganizationId,
        Guid actorAccountId,
        string? donorBatchReference,
        CancellationToken cancellationToken)
    {
        if (offerId == Guid.Empty || donorOrganizationId == Guid.Empty)
        {
            return Result.Failure<OfferTraceLinkDto>(
                new Error("safety.trace_invalid_identifiers", "OfferId and DonorOrganizationId are required."));
        }

        var existing = await dbContext.OfferTraceLinks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.OfferId == offerId, cancellationToken);
        if (existing is not null)
        {
            return Result.Failure<OfferTraceLinkDto>(
                new Error("safety.trace_already_registered", $"Trace link already exists for offer '{offerId}'."));
        }

        var now = timeProvider.GetUtcNow();
        var link = OfferTraceLink.Register(offerId, donorOrganizationId, donorBatchReference, now);
        var evt = SafetyTraceEvent.Create(
            link.Id,
            SafetyTraceEventType.OfferTraceRegistered,
            actorAccountId == Guid.Empty ? null : actorAccountId,
            offerId,
            now);

        dbContext.OfferTraceLinks.Add(link);
        dbContext.SafetyTraceEvents.Add(evt);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(link, [evt]));
    }

    public async Task<Result<OfferTraceLinkDto>> LinkClaimAsync(
        Guid offerId,
        Guid claimId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var link = await dbContext.OfferTraceLinks
            .FirstOrDefaultAsync(t => t.OfferId == offerId, cancellationToken);
        if (link is null)
        {
            return Result.Failure<OfferTraceLinkDto>(
                new Error("safety.trace_not_found", $"Trace link for offer '{offerId}' was not found."));
        }

        var now = timeProvider.GetUtcNow();
        var result = link.LinkClaim(claimId, now);
        if (result.IsFailure)
        {
            return Result.Failure<OfferTraceLinkDto>(result.Error);
        }

        var evt = SafetyTraceEvent.Create(
            link.Id,
            SafetyTraceEventType.ClaimLinked,
            actorAccountId == Guid.Empty ? null : actorAccountId,
            claimId,
            now);

        dbContext.SafetyTraceEvents.Add(evt);
        await dbContext.SaveChangesAsync(cancellationToken);

        return await GetByOfferIdAsync(offerId, cancellationToken);
    }

    public async Task<Result<OfferTraceLinkDto>> LinkCollectionAsync(
        Guid offerId,
        Guid collectionId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var link = await dbContext.OfferTraceLinks
            .FirstOrDefaultAsync(t => t.OfferId == offerId, cancellationToken);
        if (link is null)
        {
            return Result.Failure<OfferTraceLinkDto>(
                new Error("safety.trace_not_found", $"Trace link for offer '{offerId}' was not found."));
        }

        var now = timeProvider.GetUtcNow();
        var result = link.LinkCollection(collectionId, now);
        if (result.IsFailure)
        {
            return Result.Failure<OfferTraceLinkDto>(result.Error);
        }

        var evt = SafetyTraceEvent.Create(
            link.Id,
            SafetyTraceEventType.CollectionLinked,
            actorAccountId == Guid.Empty ? null : actorAccountId,
            collectionId,
            now);

        dbContext.SafetyTraceEvents.Add(evt);
        await dbContext.SaveChangesAsync(cancellationToken);

        return await GetByOfferIdAsync(offerId, cancellationToken);
    }

    public async Task<Result<OfferTraceLinkDto>> GetByOfferIdAsync(
        Guid offerId,
        CancellationToken cancellationToken)
    {
        var link = await dbContext.OfferTraceLinks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.OfferId == offerId, cancellationToken);
        if (link is null)
        {
            return Result.Failure<OfferTraceLinkDto>(
                new Error("safety.trace_not_found", $"Trace link for offer '{offerId}' was not found."));
        }

        var events = await dbContext.SafetyTraceEvents
            .AsNoTracking()
            .Where(e => e.TraceLinkId == link.Id)
            .OrderBy(e => e.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        return Result.Success(ToDto(link, events));
    }

    private static OfferTraceLinkDto ToDto(OfferTraceLink link, IReadOnlyList<SafetyTraceEvent> events)
        => new(
            link.Id,
            link.TraceCode,
            link.OfferId,
            link.DonorOrganizationId,
            link.DonorBatchReference,
            link.ClaimId,
            link.CollectionId,
            link.CreatedAtUtc,
            link.ClaimLinkedAtUtc,
            link.CollectionLinkedAtUtc,
            events.Select(e => new SafetyTraceEventDto(
                e.Id,
                e.EventType,
                e.ActorAccountId,
                e.ReferenceId,
                e.OccurredAtUtc)).ToList());
}
