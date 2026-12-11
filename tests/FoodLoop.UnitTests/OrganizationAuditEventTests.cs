using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationAuditEventTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidInputs_ShouldTrimAndTruncateLongSummary()
    {
        var orgId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var longSummary = new string('A', OrganizationAuditEvent.MaxSummaryLength + 50);

        var audit = OrganizationAuditEvent.Create(
            orgId,
            OrganizationAuditEventType.ProfileUpdated,
            actorId,
            $"  {longSummary}  ",
            FixedNow);

        Assert.NotEqual(Guid.Empty, audit.Id);
        Assert.Equal(orgId, audit.OrganizationId);
        Assert.Equal(actorId, audit.ActorAccountId);
        Assert.Equal(OrganizationAuditEvent.MaxSummaryLength, audit.Summary.Length);
        Assert.Equal(FixedNow, audit.OccurredAtUtc);
    }

    [Fact]
    public void Create_WithInvalidInputs_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(() =>
            OrganizationAuditEvent.Create(Guid.Empty, OrganizationAuditEventType.OrganizationCreated, null, "Created", FixedNow));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OrganizationAuditEvent.Create(Guid.NewGuid(), (OrganizationAuditEventType)999, null, "Created", FixedNow));

        Assert.Throws<ArgumentException>(() =>
            OrganizationAuditEvent.Create(Guid.NewGuid(), OrganizationAuditEventType.OrganizationCreated, null, "   ", FixedNow));
    }
}
