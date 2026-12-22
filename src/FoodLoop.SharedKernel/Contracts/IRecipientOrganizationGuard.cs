namespace FoodLoop.SharedKernel.Contracts;

public enum RecipientDiscoveryAccessStatus
{
    Allowed = 0,
    OrganizationNotFound = 1,
    Forbidden = 2,
    NotVerifiedOrSuspended = 3
}

public sealed record RecipientDiscoveryAccessResult(
    RecipientDiscoveryAccessStatus Status,
    string? FailureReason = null);

/// <summary>
/// Cross-module contract allowing Discovery to verify recipient organization eligibility without direct module coupling.
/// </summary>
public interface IRecipientOrganizationGuard
{
    Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);
}
