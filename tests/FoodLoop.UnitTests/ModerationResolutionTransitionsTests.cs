using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;

namespace FoodLoop.UnitTests;

public sealed class ModerationResolutionTransitionsTests
{
    private sealed class InMemoryIssueRepo(IssueReport report) : IIssueReportRepository
    {
        public List<IssueAuditRecord> Audits { get; } = [];

        public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult<IssueReport?>(report.Id == issueId ? report : null);

        public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken)
            => Task.FromResult<IssueEvidence?>(null);

        public Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(IssueStatus? status, IssueType? issueType, IssueTargetKind? targetKind, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<IssueReport>, int)>(([report], 1));

        public Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult<(IssueReport, IReadOnlyList<IssueEvidence>, IReadOnlyList<IssueAuditRecord>)?>(null);

        public Task<Result> CreateAsync(IssueReport r, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
            Guid issueId,
            Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action,
            CancellationToken cancellationToken)
        {
            if (report.Id != issueId) return Result.Failure<T>(new Error("moderation.not_found", "Not found."));
            var outcome = await action(report, cancellationToken);
            if (outcome.IsFailure) return Result.Failure<T>(outcome.Error);
            Audits.Add(outcome.Value.Audit);
            return Result.Success(outcome.Value.Value);
        }
    }

    [Fact]
    public async Task TransitionIssueStatus_RecordsReasonAndActorAudit_AndBlocksInvalidTransitions()
    {
        var adminId = Guid.NewGuid();
        var report = IssueReport.Create(
            Guid.NewGuid(), null, IssueTargetKind.Offer, Guid.NewGuid(), null, null, Guid.NewGuid(),
            IssueType.UnsafeFood, "Spoiled.", DateTimeOffset.UtcNow).Value;

        var repo = new InMemoryIssueRepo(report);
        var service = new IssueReportingService(repo, TimeProvider.System);

        // 1. Open -> UnderReview
        var review = await service.TransitionIssueStatusAsync(adminId, report.Id, new TransitionIssueStatusRequest(IssueStatus.UnderReview), CancellationToken.None);
        Assert.True(review.IsSuccess);
        Assert.Equal(IssueStatus.UnderReview, review.Value.Status);

        // 2. UnderReview -> Resolved without reason -> moderation.resolution_reason_required
        var noReason = await service.TransitionIssueStatusAsync(adminId, report.Id, new TransitionIssueStatusRequest(IssueStatus.Resolved), CancellationToken.None);
        Assert.True(noReason.IsFailure);
        Assert.Equal("moderation.resolution_reason_required", noReason.Error.Code);

        // 3. UnderReview -> ActionTaken -> Resolved
        var actionTaken = await service.TransitionIssueStatusAsync(adminId, report.Id, new TransitionIssueStatusRequest(IssueStatus.ActionTaken, "Offer hidden."), CancellationToken.None);
        Assert.True(actionTaken.IsSuccess);

        var resolved = await service.TransitionIssueStatusAsync(adminId, report.Id, new TransitionIssueStatusRequest(IssueStatus.Resolved, "Verified fix."), CancellationToken.None);
        Assert.True(resolved.IsSuccess);
        Assert.Equal(IssueStatus.Resolved, resolved.Value.Status);
        Assert.Equal(adminId, resolved.Value.ResolvedByAccountId);
        Assert.Equal("Verified fix.", resolved.Value.ResolutionReason);
        Assert.Equal(3, repo.Audits.Count);
        Assert.All(repo.Audits, a => Assert.Equal(adminId, a.ActorAccountId));

        // 4. Terminal state cannot transition
        var invalid = await service.TransitionIssueStatusAsync(adminId, report.Id, new TransitionIssueStatusRequest(IssueStatus.Dismissed, "Too late"), CancellationToken.None);
        Assert.True(invalid.IsFailure);
        Assert.Equal("moderation.invalid_transition", invalid.Error.Code);
    }
}
