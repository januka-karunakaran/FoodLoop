using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationEligibilityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 13, 0, 0, TimeSpan.Zero);

    private static Organization CreateVerifiedOrg(OrganizationType type, Guid ownerId)
    {
        var org = Organization.Create($"Org-{Guid.NewGuid():N}", type, ownerId, "REG-1", FixedNow);
        org.UpdateProfile("10 Rd", "Colombo", "Colombo", null, "0771234567", "a@b.lk", "Colombo", null, null, FixedNow);
        org.SubmitForVerification(hasEvidence: true, FixedNow);
        org.Approve("Approved", FixedNow);
        return org;
    }

    [Fact]
    public void EvaluatePublishEligibility_ShouldEnforceVerifiedDonorAndOwnerOrStaffRole()
    {
        var ownerId = Guid.NewGuid();
        var donor = CreateVerifiedOrg(OrganizationType.Donor, ownerId);
        var ownerMembership = OrganizationMembership.CreateOwner(donor.Id, ownerId, FixedNow);

        var ok = OrganizationEligibilityService.EvaluatePublishEligibility(donor, ownerMembership);
        Assert.True(ok.IsEligible);
        Assert.Null(ok.FailureCode);

        // Collector cannot publish
        var collectorMembership = OrganizationMembership.CreateMember(donor.Id, Guid.NewGuid(), OrganizationRole.Collector, ownerId, FixedNow);
        var collectorResult = OrganizationEligibilityService.EvaluatePublishEligibility(donor, collectorMembership);
        Assert.False(collectorResult.IsEligible);
        Assert.Equal("organizations.insufficient_role", collectorResult.FailureCode);

        // Recipient org cannot publish
        var recipient = CreateVerifiedOrg(OrganizationType.Recipient, ownerId);
        var recipientResult = OrganizationEligibilityService.EvaluatePublishEligibility(recipient, ownerMembership);
        Assert.False(recipientResult.IsEligible);
        Assert.Equal("organizations.wrong_type_for_publish", recipientResult.FailureCode);

        // Suspended donor is immediately blocked
        donor.Suspend("Safety violation", FixedNow.AddMinutes(5));
        var suspendedResult = OrganizationEligibilityService.EvaluatePublishEligibility(donor, ownerMembership);
        Assert.False(suspendedResult.IsEligible);
        Assert.Equal("organizations.suspended", suspendedResult.FailureCode);
    }

    [Fact]
    public void EvaluateClaimEligibility_ShouldAllowVerifiedRecipientCollectorAndBlockSuspended()
    {
        var ownerId = Guid.NewGuid();
        var recipient = CreateVerifiedOrg(OrganizationType.Recipient, ownerId);
        var collectorMembership = OrganizationMembership.CreateMember(recipient.Id, Guid.NewGuid(), OrganizationRole.Collector, ownerId, FixedNow);

        var ok = OrganizationEligibilityService.EvaluateClaimEligibility(recipient, collectorMembership);
        Assert.True(ok.IsEligible);

        recipient.Suspend("Expired license", FixedNow.AddMinutes(5));
        var suspended = OrganizationEligibilityService.EvaluateClaimEligibility(recipient, collectorMembership);
        Assert.False(suspended.IsEligible);
        Assert.Equal("organizations.suspended", suspended.FailureCode);
    }
}
