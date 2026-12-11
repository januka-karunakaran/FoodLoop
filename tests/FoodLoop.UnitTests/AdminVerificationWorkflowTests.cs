using FoodLoop.Api.Endpoints;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class AdminVerificationWorkflowTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void VerificationDecisionRequestValidator_ShouldRequireNonEmptyNotesWithinLimit()
    {
        var validator = new VerificationDecisionRequestValidator();

        Assert.False(validator.Validate(new VerificationDecisionRequest(null)).IsValid);
        Assert.False(validator.Validate(new VerificationDecisionRequest("   ")).IsValid);
        Assert.False(validator.Validate(new VerificationDecisionRequest(new string('A', 2001))).IsValid);
        Assert.True(validator.Validate(new VerificationDecisionRequest("Missing municipal registration certificate.")).IsValid);
    }

    [Fact]
    public void Reject_WithoutNotes_ShouldThrowArgumentException()
    {
        var org = Organization.Create("Test Bakery", OrganizationType.Donor, Guid.NewGuid(), null, FixedNow);
        org.UpdateProfile("10 Rd", "Colombo", "Colombo", null, "0771234567", "a@b.lk", "Colombo", null, null, FixedNow);
        org.SubmitForVerification(hasEvidence: true, FixedNow);

        Assert.Throws<ArgumentException>(() => org.Reject("   ", FixedNow.AddMinutes(1)));
        Assert.Throws<ArgumentException>(() => org.RequestMoreInfo("", FixedNow.AddMinutes(1)));
    }
}
