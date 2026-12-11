using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

public enum OrganizationPermission
{
    ViewProfile = 1,
    EditProfile = 2,
    ManageEvidence = 3,
    SubmitVerification = 4,
    ManageMembers = 5,
    PublishOffers = 6,
    ClaimOffers = 7,
    ExecutePickup = 8
}

public sealed record OrganizationScopedPermissions(
    Guid OrganizationId,
    bool IsActiveMember,
    OrganizationRole? Role,
    MembershipStatus? Status,
    IReadOnlyCollection<OrganizationPermission> Permissions);

public interface IOrganizationPermissionResolver
{
    Task<OrganizationScopedPermissions> ResolveAsync(
        Guid organizationId,
        Guid accountId,
        CancellationToken cancellationToken);

    Task<bool> HasPermissionAsync(
        Guid organizationId,
        Guid accountId,
        OrganizationPermission permission,
        CancellationToken cancellationToken);
}

/// <summary>
/// Resolves organization-scoped permissions for a user account strictly within a single organization boundary.
/// </summary>
public sealed class OrganizationPermissionResolver(
    OrganizationsDbContext dbContext) : IOrganizationPermissionResolver
{
    private static readonly OrganizationPermission[] OwnerPermissions =
    [
        OrganizationPermission.ViewProfile,
        OrganizationPermission.EditProfile,
        OrganizationPermission.ManageEvidence,
        OrganizationPermission.SubmitVerification,
        OrganizationPermission.ManageMembers,
        OrganizationPermission.PublishOffers,
        OrganizationPermission.ClaimOffers,
        OrganizationPermission.ExecutePickup
    ];

    private static readonly OrganizationPermission[] StaffPermissions =
    [
        OrganizationPermission.ViewProfile,
        OrganizationPermission.EditProfile,
        OrganizationPermission.ManageEvidence,
        OrganizationPermission.SubmitVerification,
        OrganizationPermission.PublishOffers,
        OrganizationPermission.ClaimOffers,
        OrganizationPermission.ExecutePickup
    ];

    private static readonly OrganizationPermission[] CollectorPermissions =
    [
        OrganizationPermission.ViewProfile,
        OrganizationPermission.ClaimOffers,
        OrganizationPermission.ExecutePickup
    ];

    public async Task<OrganizationScopedPermissions> ResolveAsync(
        Guid organizationId,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        if (organizationId == Guid.Empty || accountId == Guid.Empty)
        {
            return new OrganizationScopedPermissions(organizationId, false, null, null, []);
        }

        var membership = await dbContext.Memberships
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.OrganizationId == organizationId && m.AccountId == accountId,
                cancellationToken);

        if (membership is null)
        {
            return new OrganizationScopedPermissions(organizationId, false, null, null, []);
        }

        if (membership.Status != MembershipStatus.Active)
        {
            return new OrganizationScopedPermissions(
                organizationId,
                false,
                membership.Role,
                membership.Status,
                []);
        }

        return new OrganizationScopedPermissions(
            organizationId,
            true,
            membership.Role,
            membership.Status,
            GetPermissionsForRole(membership.Role));
    }

    public async Task<bool> HasPermissionAsync(
        Guid organizationId,
        Guid accountId,
        OrganizationPermission permission,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolveAsync(organizationId, accountId, cancellationToken);
        return resolved.IsActiveMember && resolved.Permissions.Contains(permission);
    }

    public static IReadOnlyCollection<OrganizationPermission> GetPermissionsForRole(OrganizationRole role) =>
        role switch
        {
            OrganizationRole.Owner => OwnerPermissions,
            OrganizationRole.Staff => StaffPermissions,
            OrganizationRole.Collector => CollectorPermissions,
            _ => []
        };
}
