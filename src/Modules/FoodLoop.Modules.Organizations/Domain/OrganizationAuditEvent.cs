namespace FoodLoop.Modules.Organizations.Domain;

public enum OrganizationAuditEventType
{
    OrganizationCreated = 1,
    ProfileUpdated = 2,
    EvidenceUploaded = 3,
    VerificationSubmitted = 4,
    VerificationApproved = 5,
    VerificationMoreInfoRequested = 6,
    VerificationRejected = 7,
    OrganizationSuspended = 8,
    OrganizationReinstated = 9,
    InvitationIssued = 10,
    InvitationAccepted = 11,
    MembershipRevoked = 12,
    OrganizationFlagged = 13,
    OrganizationFlagCleared = 14
}

/// <summary>
/// Privacy-safe audit record for organization lifecycle, membership, and verification events.
/// Never stores private evidence storage keys, file contents, or raw invitation tokens.
/// </summary>
public sealed class OrganizationAuditEvent
{
    public const int MaxSummaryLength = 500;

    private OrganizationAuditEvent()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public OrganizationAuditEventType EventType { get; private set; }

    public Guid? ActorAccountId { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; private set; }

    public static OrganizationAuditEvent Create(
        Guid organizationId,
        OrganizationAuditEventType eventType,
        Guid? actorAccountId,
        string summary,
        DateTimeOffset occurredAtUtc)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId cannot be empty.", nameof(organizationId));
        }

        if (!Enum.IsDefined(eventType))
        {
            throw new ArgumentOutOfRangeException(nameof(eventType), eventType, "Unsupported organization audit event type.");
        }

        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new ArgumentException("Audit event summary is required.", nameof(summary));
        }

        var trimmedSummary = summary.Trim();
        if (trimmedSummary.Length > MaxSummaryLength)
        {
            trimmedSummary = trimmedSummary[..MaxSummaryLength];
        }

        return new OrganizationAuditEvent
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            EventType = eventType,
            ActorAccountId = actorAccountId == Guid.Empty ? null : actorAccountId,
            Summary = trimmedSummary,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
