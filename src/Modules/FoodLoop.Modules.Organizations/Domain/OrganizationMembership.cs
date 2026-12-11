namespace FoodLoop.Modules.Organizations.Domain;

/// <summary>
/// Links a user account to an organization with a scoped role and active/revoked status.
/// </summary>
public sealed class OrganizationMembership
{
    private OrganizationMembership()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid AccountId { get; private set; }

    public OrganizationRole Role { get; private set; }

    public MembershipStatus Status { get; private set; }

    public Guid GrantedByAccountId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public static OrganizationMembership CreateOwner(
        Guid organizationId,
        Guid accountId,
        DateTimeOffset utcNow) =>
        CreateMember(organizationId, accountId, OrganizationRole.Owner, accountId, utcNow);

    public static OrganizationMembership CreateMember(
        Guid organizationId,
        Guid accountId,
        OrganizationRole role,
        Guid grantedByAccountId,
        DateTimeOffset utcNow)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("AccountId cannot be empty.", nameof(accountId));
        }

        if (grantedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("GrantedByAccountId cannot be empty.", nameof(grantedByAccountId));
        }

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "Unsupported organization role.");
        }

        return new OrganizationMembership
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            AccountId = accountId,
            Role = role,
            Status = MembershipStatus.Active,
            GrantedByAccountId = grantedByAccountId,
            CreatedAtUtc = utcNow
        };
    }

    public void Revoke(Guid revokedByAccountId, DateTimeOffset utcNow)
    {
        if (revokedByAccountId == Guid.Empty)
        {
            throw new ArgumentException("RevokedByAccountId cannot be empty.", nameof(revokedByAccountId));
        }

        if (Role == OrganizationRole.Owner)
        {
            throw new InvalidOperationException("Organization owner membership cannot be revoked.");
        }

        if (Status == MembershipStatus.Revoked)
        {
            throw new InvalidOperationException("Membership is already revoked.");
        }

        Status = MembershipStatus.Revoked;
        RevokedAtUtc = utcNow;
    }
}
