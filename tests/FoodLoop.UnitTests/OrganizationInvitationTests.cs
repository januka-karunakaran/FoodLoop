using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationInvitationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithOwnerRole_ShouldThrowArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OrganizationInvitation.Create(
                Guid.NewGuid(),
                "owner@foodloop.lk",
                OrganizationRole.Owner,
                "raw-token",
                Guid.NewGuid(),
                FixedNow,
                TimeSpan.FromDays(1)));
    }

    [Fact]
    public void Accept_ShouldSucceedOnce_AndRejectReplayExpiryAndWrongIdentity()
    {
        var orgId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var invitation = OrganizationInvitation.Create(
            orgId,
            "Staff.Member@foodloop.lk",
            OrganizationRole.Staff,
            "secret-token-123",
            inviterId,
            FixedNow,
            TimeSpan.FromHours(24));

        // Wrong identity
        Assert.Throws<UnauthorizedAccessException>(() =>
            invitation.Accept(Guid.NewGuid(), "other@foodloop.lk", FixedNow.AddHours(1)));

        // Expired
        Assert.Throws<InvalidOperationException>(() =>
            invitation.Accept(Guid.NewGuid(), "staff.member@foodloop.lk", FixedNow.AddHours(25)));

        // Valid acceptance (case-insensitive email)
        var acceptorId = Guid.NewGuid();
        invitation.Accept(acceptorId, "staff.member@foodloop.lk", FixedNow.AddHours(2));
        Assert.Equal(acceptorId, invitation.AcceptedByAccountId);
        Assert.NotNull(invitation.AcceptedAtUtc);

        // Replay rejected
        Assert.Throws<InvalidOperationException>(() =>
            invitation.Accept(acceptorId, "staff.member@foodloop.lk", FixedNow.AddHours(3)));
    }
}
