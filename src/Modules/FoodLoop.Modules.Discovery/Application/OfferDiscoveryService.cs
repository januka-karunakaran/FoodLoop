using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Discovery.Application;

public sealed record DiscoverOffersResponse(
    Guid RecipientOrganizationId,
    IReadOnlyList<OfferDiscoveryCandidate> Items,
    int TotalCount,
    DateTimeOffset EvaluatedAtUtc);

public interface IOfferDiscoveryService
{
    Task<Result<DiscoverOffersResponse>> DiscoverAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Coordinates verified recipient authorization and offer visibility filtering for discovery.
/// </summary>
public sealed class OfferDiscoveryService(
    IRecipientOrganizationGuard recipientGuard,
    IOfferDiscoveryReadSource offerReadSource,
    TimeProvider timeProvider) : IOfferDiscoveryService
{
    public async Task<Result<DiscoverOffersResponse>> DiscoverAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var access = await recipientGuard.CheckDiscoveryAccessAsync(
            recipientOrganizationId,
            actorAccountId,
            cancellationToken);

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            var error = access.Status switch
            {
                RecipientDiscoveryAccessStatus.OrganizationNotFound => new Error("discovery.organization_not_found", access.FailureReason ?? "Recipient organization was not found."),
                RecipientDiscoveryAccessStatus.NotVerifiedOrSuspended => new Error("discovery.recipient_not_verified_or_suspended", access.FailureReason ?? "Recipient organization must be verified and active to discover offers."),
                _ => new Error("discovery.forbidden", access.FailureReason ?? "You do not have permission to discover offers for this organization.")
            };

            return Result.Failure<DiscoverOffersResponse>(error);
        }

        var now = timeProvider.GetUtcNow();
        var candidates = await offerReadSource.QueryDiscoverableCandidatesAsync(now, cancellationToken);
        var visible = candidates.Where(c => OfferVisibilityPolicy.IsVisible(c, now)).ToList();

        return Result.Success(new DiscoverOffersResponse(
            recipientOrganizationId,
            visible,
            visible.Count,
            now));
    }
}
