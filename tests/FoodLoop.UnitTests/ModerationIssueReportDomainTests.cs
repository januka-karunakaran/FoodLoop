using FoodLoop.Modules.Moderation.Domain;

namespace FoodLoop.UnitTests;

public sealed class ModerationIssueReportDomainTests
{
    [Fact]
    public void IssueReport_Create_EnforcesControlledTypesAndTargetLinkage()
    {
        var now = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);
        var reporter = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var claimId = Guid.NewGuid();
        var pickupId = Guid.NewGuid();
        var orgId = Guid.NewGuid();

        // 1. Handover issue types (NoShow, QuantityMismatch, PackagingDamage) require Pickup or Claim linkage
        var noShowOnOffer = IssueReport.Create(
            reporter, orgId, IssueTargetKind.Offer, offerId, null, null, null,
            IssueType.NoShow, "Donor was not at pickup site.", now);
        Assert.True(noShowOnOffer.IsFailure);
        Assert.Equal("moderation.handover_linkage_required", noShowOnOffer.Error.Code);

        var mismatchOnOrg = IssueReport.Create(
            reporter, orgId, IssueTargetKind.Organization, null, null, null, orgId,
            IssueType.QuantityMismatch, "Wrong quantity.", now);
        Assert.True(mismatchOnOrg.IsFailure);
        Assert.Equal("moderation.handover_linkage_required", mismatchOnOrg.Error.Code);

        // 2. Missing target identifier for Offer -> moderation.invalid_target_linkage
        var missingOffer = IssueReport.Create(
            reporter, null, IssueTargetKind.Offer, null, null, null, null,
            IssueType.UnsafeFood, "Spoiled food.", now);
        Assert.True(missingOffer.IsFailure);
        Assert.Equal("moderation.invalid_target_linkage", missingOffer.Error.Code);

        // 3. Valid Pickup issue reports for NoShow, QuantityMismatch, PackagingDamage
        foreach (var type in new[] { IssueType.NoShow, IssueType.QuantityMismatch, IssueType.PackagingDamage })
        {
            var created = IssueReport.Create(
                reporter, orgId, IssueTargetKind.Pickup, offerId, claimId, pickupId, null,
                type, $"Handover issue: {type}", now);
            Assert.True(created.IsSuccess);
            Assert.Equal(IssueStatus.Open, created.Value.Status);
            Assert.Equal(type, created.Value.IssueType);
            Assert.Equal(pickupId, created.Value.PickupId);
        }

        // 4. Valid Offer issue report for UnsafeFood
        var offerReport = IssueReport.Create(
            reporter, null, IssueTargetKind.Offer, offerId, null, null, null,
            IssueType.UnsafeFood, "Temperature abuse observed.", now);
        Assert.True(offerReport.IsSuccess);
        Assert.Equal(IssueTargetKind.Offer, offerReport.Value.TargetKind);
    }

    [Fact]
    public void IssueModerationStateMachine_EnforcesValidTransitions_AndRequiresResolutionReason()
    {
        var now = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);
        var adminId = Guid.NewGuid();
        var report = IssueReport.Create(
            Guid.NewGuid(), null, IssueTargetKind.Offer, Guid.NewGuid(), null, null, null,
            IssueType.InaccurateListing, "Wrong category.", now).Value;

        // Open -> UnderReview (no reason required)
        Assert.True(report.TransitionTo(IssueStatus.UnderReview, null, adminId, now).IsSuccess);
        Assert.Equal(IssueStatus.UnderReview, report.Status);

        // UnderReview -> ActionTaken requires reason
        var noReason = report.TransitionTo(IssueStatus.ActionTaken, " ", adminId, now);
        Assert.True(noReason.IsFailure);
        Assert.Equal("moderation.resolution_reason_required", noReason.Error.Code);

        // UnderReview -> ActionTaken -> Resolved
        Assert.True(report.TransitionTo(IssueStatus.ActionTaken, "Offer hidden pending donor fix.", adminId, now).IsSuccess);
        Assert.True(report.TransitionTo(IssueStatus.Resolved, "Donor corrected listing.", adminId, now).IsSuccess);
        Assert.Equal(IssueStatus.Resolved, report.Status);
        Assert.NotNull(report.ResolvedAtUtc);

        // Terminal state cannot transition
        var afterTerminal = report.TransitionTo(IssueStatus.Dismissed, "Re-close", adminId, now);
        Assert.True(afterTerminal.IsFailure);
        Assert.Equal("moderation.invalid_transition", afterTerminal.Error.Code);
    }
}
