namespace FoodLoop.SharedKernel.Contracts;

public sealed record OfferIssueContext(
    Guid OfferId,
    Guid DonorOrganizationId,
    bool IsPubliclyVisible);

/// <summary>
/// Cross-module contract allowing Moderation to verify offer existence and visibility before accepting an issue report.
/// </summary>
public interface IOfferIssueContextReader
{
    Task<OfferIssueContext?> GetOfferContextAsync(
        Guid offerId,
        CancellationToken cancellationToken);
}
