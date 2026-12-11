using FoodLoop.Api.Endpoints;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationMembershipTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void CreateOwner_WithValidIds_ShouldAssignOwnerRoleAndActiveStatus()
    {
        var orgId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        var membership = OrganizationMembership.CreateOwner(orgId, accountId, FixedNow);

        Assert.NotEqual(Guid.Empty, membership.Id);
        Assert.Equal(orgId, membership.OrganizationId);
        Assert.Equal(accountId, membership.AccountId);
        Assert.Equal(OrganizationRole.Owner, membership.Role);
        Assert.Equal(MembershipStatus.Active, membership.Status);
        Assert.Equal(accountId, membership.GrantedByAccountId);
        Assert.Equal(FixedNow, membership.CreatedAtUtc);
        Assert.Null(membership.RevokedAtUtc);
    }

    [Fact]
    public void CreateMember_WithEmptyIdsOrInvalidRole_ShouldThrow()
    {
        var validId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() =>
            OrganizationMembership.CreateMember(Guid.Empty, validId, OrganizationRole.Staff, validId, FixedNow));

        Assert.Throws<ArgumentException>(() =>
            OrganizationMembership.CreateMember(validId, Guid.Empty, OrganizationRole.Staff, validId, FixedNow));

        Assert.Throws<ArgumentException>(() =>
            OrganizationMembership.CreateMember(validId, validId, OrganizationRole.Staff, Guid.Empty, FixedNow));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OrganizationMembership.CreateMember(validId, validId, (OrganizationRole)999, validId, FixedNow));
    }

    [Fact]
    public void CreateOrganizationRequestValidator_ShouldRejectInvalidAndAcceptValid()
    {
        var validator = new CreateOrganizationRequestValidator();

        Assert.False(validator.Validate(new CreateOrganizationRequest("", OrganizationType.Donor)).IsValid);
        Assert.False(validator.Validate(new CreateOrganizationRequest("A", OrganizationType.Donor)).IsValid);
        Assert.False(validator.Validate(new CreateOrganizationRequest("Valid Org", (OrganizationType)42)).IsValid);
        Assert.True(validator.Validate(new CreateOrganizationRequest("Valid Org", OrganizationType.Recipient, "REG-1")).IsValid);
    }
}
