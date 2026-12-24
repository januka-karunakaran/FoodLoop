namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Append-only audit record for issue report creation and moderation actions.
/// </summary>
public sealed class IssueAuditRecord
{
    public const int MaxActionLength = 100;
    public const int MaxSummaryLength = 1000;

    public Guid Id { get; private set; }
    public Guid IssueReportId { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public IssueStatus? PreviousStatus { get; private set; }
    public IssueStatus NewStatus { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; private set; }

    private IssueAuditRecord()
    {
    }

    public static IssueAuditRecord Create(
        Guid issueReportId,
        Guid? actorAccountId,
        string action,
        IssueStatus? previousStatus,
        IssueStatus newStatus,
        string summary,
        DateTimeOffset occurredAtUtc)
    {
        var trimmedAction = string.IsNullOrWhiteSpace(action) ? "Unknown" : action.Trim();
        if (trimmedAction.Length > MaxActionLength)
        {
            trimmedAction = trimmedAction[..MaxActionLength];
        }

        var trimmedSummary = string.IsNullOrWhiteSpace(summary) ? string.Empty : summary.Trim();
        if (trimmedSummary.Length > MaxSummaryLength)
        {
            trimmedSummary = trimmedSummary[..MaxSummaryLength];
        }

        return new IssueAuditRecord
        {
            Id = Guid.NewGuid(),
            IssueReportId = issueReportId,
            ActorAccountId = actorAccountId == Guid.Empty ? null : actorAccountId,
            Action = trimmedAction,
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Summary = trimmedSummary,
            OccurredAtUtc = occurredAtUtc
        };
    }
}
