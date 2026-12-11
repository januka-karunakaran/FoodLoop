using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationModelTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(OrganizationType.Donor)]
    [InlineData(OrganizationType.Recipient)]
    public void Create_WithValidInputs_ShouldInitializeInDraftState(OrganizationType type)
    {
        var creatorId = Guid.NewGuid();
        var org = Organization.Create(
            "  Colombo Surplus Kitchen  ",
            type,
            creatorId,
            "  REG-2026-001  ",
            FixedNow);

        Assert.NotEqual(Guid.Empty, org.Id);
        Assert.Equal("Colombo Surplus Kitchen", org.Name);
        Assert.Equal("COLOMBO SURPLUS KITCHEN", org.NormalizedName);
        Assert.Equal("REG-2026-001", org.RegistrationNumber);
        Assert.Equal(type, org.Type);
        Assert.Equal(OrganizationVerificationStatus.Draft, org.VerificationStatus);
        Assert.False(org.IsEligibleForMarketplace);
        Assert.Equal(creatorId, org.CreatedByAccountId);
        Assert.Equal(FixedNow, org.CreatedAtUtc);
        Assert.Equal(FixedNow, org.UpdatedAtUtc);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    public void Create_WithInvalidName_ShouldThrowArgumentException(string invalidName)
    {
        Assert.Throws<ArgumentException>(() =>
            Organization.Create(invalidName, OrganizationType.Donor, Guid.NewGuid(), null, FixedNow));
    }

    [Fact]
    public void Create_WithNameExceedingMaxLength_ShouldThrowArgumentException()
    {
        var tooLongName = new string('X', Organization.MaxNameLength + 1);

        Assert.Throws<ArgumentException>(() =>
            Organization.Create(tooLongName, OrganizationType.Recipient, Guid.NewGuid(), null, FixedNow));
    }

    [Fact]
    public void Create_WithEmptyCreatorId_ShouldThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            Organization.Create("Valid Org", OrganizationType.Donor, Guid.Empty, null, FixedNow));
    }

    [Fact]
    public void Create_WithUndefinedOrganizationType_ShouldThrowArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Organization.Create("Valid Org", (OrganizationType)999, Guid.NewGuid(), null, FixedNow));
    }

    [Fact]
    public void Create_WithTooLongRegistrationNumber_ShouldThrowArgumentException()
    {
        var tooLongReg = new string('9', Organization.MaxRegistrationNumberLength + 1);

        Assert.Throws<ArgumentException>(() =>
            Organization.Create("Valid Org", OrganizationType.Donor, Guid.NewGuid(), tooLongReg, FixedNow));
    }

    [Theory]
    [InlineData(OrganizationVerificationStatus.Draft, OrganizationVerificationStatus.PendingReview, true)]
    [InlineData(OrganizationVerificationStatus.Draft, OrganizationVerificationStatus.Verified, false)]
    [InlineData(OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.Verified, true)]
    [InlineData(OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.NeedsMoreInfo, true)]
    [InlineData(OrganizationVerificationStatus.PendingReview, OrganizationVerificationStatus.Rejected, true)]
    [InlineData(OrganizationVerificationStatus.Verified, OrganizationVerificationStatus.Suspended, true)]
    [InlineData(OrganizationVerificationStatus.Suspended, OrganizationVerificationStatus.Verified, true)]
    [InlineData(OrganizationVerificationStatus.Rejected, OrganizationVerificationStatus.Verified, false)]
    public void CanTransitionTo_ShouldEnforceVerificationLifecycleRules(
        OrganizationVerificationStatus current,
        OrganizationVerificationStatus target,
        bool expected)
    {
        var org = Organization.Create("Lifecycle Org", OrganizationType.Recipient, Guid.NewGuid(), null, FixedNow);
        typeof(Organization)
            .GetProperty(nameof(Organization.VerificationStatus))!
            .SetValue(org, current);

        Assert.Equal(expected, org.CanTransitionTo(target));
    }
}
