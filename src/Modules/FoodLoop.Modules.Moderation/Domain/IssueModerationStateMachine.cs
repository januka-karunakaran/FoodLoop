using FoodLoop.SharedKernel;

namespace FoodLoop.Modules.Moderation.Domain;

/// <summary>
/// Enforces valid moderation status transitions and terminal state immutability.
/// </summary>
public static class IssueModerationStateMachine
{
    private static readonly IReadOnlyDictionary<IssueStatus, IReadOnlySet<IssueStatus>> AllowedTransitions =
        new Dictionary<IssueStatus, IReadOnlySet<IssueStatus>>
        {
            [IssueStatus.Open] = new HashSet<IssueStatus>
            {
                IssueStatus.UnderReview,
                IssueStatus.ActionTaken,
                IssueStatus.Resolved,
                IssueStatus.Dismissed
            },
            [IssueStatus.UnderReview] = new HashSet<IssueStatus>
            {
                IssueStatus.ActionTaken,
                IssueStatus.Resolved,
                IssueStatus.Dismissed
            },
            [IssueStatus.ActionTaken] = new HashSet<IssueStatus>
            {
                IssueStatus.Resolved
            },
            [IssueStatus.Resolved] = new HashSet<IssueStatus>(),
            [IssueStatus.Dismissed] = new HashSet<IssueStatus>()
        };

    public static bool CanTransition(IssueStatus from, IssueStatus to)
        => AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public static Result EnsureCanTransition(IssueStatus from, IssueStatus to)
    {
        if (CanTransition(from, to))
        {
            return Result.Success();
        }

        return Result.Failure(new Error(
            "moderation.invalid_transition",
            $"Issue report cannot transition from '{from}' to '{to}'."));
    }
}
