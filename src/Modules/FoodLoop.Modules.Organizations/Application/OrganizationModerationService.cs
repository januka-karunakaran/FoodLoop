using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Organizations.Application;

/// <summary>
/// Implements <see cref="IOrganizationModerationService"/> by delegating to <see cref="IOrganizationService"/>.
/// </summary>
public sealed class OrganizationModerationService(IOrganizationService organizationService) : IOrganizationModerationService
{
    public async Task<Result> SuspendOrganizationByModerationAsync(
        Guid organizationId,
        string reason,
        Guid adminAccountId,
        CancellationToken cancellationToken)
    {
        var result = await organizationService.SuspendOrganizationAsync(organizationId, reason, cancellationToken);
        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }

    public async Task<Result> FlagOrganizationAsync(
        Guid organizationId,
        string reason,
        Guid adminAccountId,
        CancellationToken cancellationToken)
    {
        var result = await organizationService.FlagOrganizationAsync(organizationId, reason, cancellationToken);
        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }

    public async Task<Result> ClearOrganizationFlagAsync(
        Guid organizationId,
        string? notes,
        Guid adminAccountId,
        CancellationToken cancellationToken)
    {
        var result = await organizationService.ClearOrganizationFlagAsync(organizationId, notes, cancellationToken);
        return result.IsFailure ? Result.Failure(result.Error) : Result.Success();
    }
}
