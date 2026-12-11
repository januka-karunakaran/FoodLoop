using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationPermissionResolverTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Revoke_ShouldBlockOwnerAndDoubleRevoke_AndRevokeStaffOrCollector()
    {
        var orgId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var ownerMembership = OrganizationMembership.CreateOwner(orgId, ownerId, FixedNow);
        Assert.Throws<InvalidOperationException>(() => ownerMembership.Revoke(ownerId, FixedNow.AddMinutes(1)));

        var collectorMembership = OrganizationMembership.CreateMember(
            orgId,
            Guid.NewGuid(),
            OrganizationRole.Collector,
            ownerId,
            FixedNow);

        collectorMembership.Revoke(ownerId, FixedNow.AddMinutes(2));
        Assert.Equal(MembershipStatus.Revoked, collectorMembership.Status);
        Assert.NotNull(collectorMembership.RevokedAtUtc);

        Assert.Throws<InvalidOperationException>(() =>
            collectorMembership.Revoke(ownerId, FixedNow.AddMinutes(3)));
    }

    [Fact]
    public void GetPermissionsForRole_ShouldReturnScopedPermissionsPerRole()
    {
        var ownerPerms = OrganizationPermissionResolver.GetPermissionsForRole(OrganizationRole.Owner);
        Assert.Contains(OrganizationPermission.ManageMembers, ownerPerms);
        Assert.Contains(OrganizationPermission.PublishOffers, ownerPerms);

        var staffPerms = OrganizationPermissionResolver.GetPermissionsForRole(OrganizationRole.Staff);
        Assert.DoesNotContain(OrganizationPermission.ManageMembers, staffPerms);
        Assert.Contains(OrganizationPermission.EditProfile, staffPerms);
        Assert.Contains(OrganizationPermission.PublishOffers, staffPerms);

        var collectorPerms = OrganizationPermissionResolver.GetPermissionsForRole(OrganizationRole.Collector);
        Assert.Contains(OrganizationPermission.ClaimOffers, collectorPerms);
        Assert.Contains(OrganizationPermission.ExecutePickup, collectorPerms);
        Assert.DoesNotContain(OrganizationPermission.EditProfile, collectorPerms);
        Assert.DoesNotContain(OrganizationPermission.PublishOffers, collectorPerms);
    }
}
