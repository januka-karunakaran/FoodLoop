namespace FoodLoop.SharedKernel.Contracts;

/// <summary>
/// Cross-module contract allowing Moderation to suspend or flag organizations while enforcing policy.
/// </summary>
public interface IOrganizationModerationService
{
    Task<Result> SuspendOrganizationByModerationAsync(
        Guid organizationId,
        string reason,
        Guid adminAccountId,
        CancellationToken cancellationToken);

    Task<Result> FlagOrganizationAsync(
        Guid organizationId,
        string reason,
        Guid adminAccountId,
        CancellationToken cancellationToken);

    Task<Result> ClearOrganizationFlagAsync(
        Guid organizationId,
        string? notes,
        Guid adminAccountId,
        CancellationToken cancellationToken);
}
