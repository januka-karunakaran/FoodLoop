using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationVerificationLifecycleTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 11, 0, 0, TimeSpan.Zero);

    private static Organization CreateCompleteOrganization()
    {
        var org = Organization.Create("Metro Food Bank", OrganizationType.Recipient, Guid.NewGuid(), "MFB-1", FixedNow);
        org.UpdateProfile(
            "100 Union Place",
            "Colombo",
            "Colombo",
            "00200",
            "+94 11 200 1000",
            "ops@metrofoodbank.lk",
            "Colombo District",
            6.9219,
            79.8562,
            FixedNow.AddMinutes(1));
        return org;
    }

    [Fact]
    public void SubmitForVerification_WithoutProfileOrEvidence_ShouldThrowInvalidOperation()
    {
        var incomplete = Organization.Create("Incomplete Org", OrganizationType.Donor, Guid.NewGuid(), null, FixedNow);
        Assert.Throws<InvalidOperationException>(() => incomplete.SubmitForVerification(hasEvidence: true, FixedNow));

        var noEvidence = CreateCompleteOrganization();
        Assert.Throws<InvalidOperationException>(() => noEvidence.SubmitForVerification(hasEvidence: false, FixedNow));
    }

    [Fact]
    public void LifecycleTransitions_ShouldEnforceValidPathsAndRejectInvalidOnes()
    {
        var org = CreateCompleteOrganization();

        org.SubmitForVerification(hasEvidence: true, FixedNow.AddMinutes(2));
        Assert.Equal(OrganizationVerificationStatus.PendingReview, org.VerificationStatus);
        Assert.NotNull(org.SubmittedAtUtc);

        // Cannot re-submit while already PendingReview
        Assert.Throws<InvalidOperationException>(() => org.SubmitForVerification(true, FixedNow.AddMinutes(3)));

        // Admin requests more info -> Owner can re-submit
        org.RequestMoreInfo("Please upload clearer municipal certificate.", FixedNow.AddMinutes(4));
        Assert.Equal(OrganizationVerificationStatus.NeedsMoreInfo, org.VerificationStatus);
        Assert.Throws<InvalidOperationException>(() => org.Approve(null, FixedNow.AddMinutes(5)));

        org.SubmitForVerification(hasEvidence: true, FixedNow.AddMinutes(6));
        Assert.Equal(OrganizationVerificationStatus.PendingReview, org.VerificationStatus);

        // Approve -> Verified -> Eligible
        org.Approve("All documents verified.", FixedNow.AddMinutes(7));
        Assert.Equal(OrganizationVerificationStatus.Verified, org.VerificationStatus);
        Assert.True(org.IsEligibleForMarketplace);
        Assert.NotNull(org.VerifiedAtUtc);

        // Suspend -> immediately ineligible; Reinstate -> eligible again
        org.Suspend("Expired food safety permit.", FixedNow.AddMinutes(8));
        Assert.Equal(OrganizationVerificationStatus.Suspended, org.VerificationStatus);
        Assert.False(org.IsEligibleForMarketplace);

        org.Reinstate("Permit renewed.", FixedNow.AddMinutes(9));
        Assert.Equal(OrganizationVerificationStatus.Verified, org.VerificationStatus);
        Assert.True(org.IsEligibleForMarketplace);
    }
}
