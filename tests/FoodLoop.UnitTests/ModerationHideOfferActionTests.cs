using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ModerationHideOfferActionTests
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

    private sealed class StubOfferModerationAction : IOfferModerationActionService
    {
        public Guid? HiddenOfferId { get; private set; }
        public string? Reason { get; private set; }

        public Task<Result> HideOfferByModerationAsync(Guid offerId, string reason, Guid adminAccountId, DateTimeOffset utcNow, CancellationToken cancellationToken)
        {
            HiddenOfferId = offerId;
            Reason = reason;
            return Task.FromResult(Result.Success());
        }
    }

    [Fact]
    public async Task HideTargetOffer_RequiresOfferLinkage_HidesOffer_AndTransitionsIssueToActionTaken()
    {
        var adminId = Guid.NewGuid();

        // 1. Organization-only issue without OfferId -> moderation.offer_linkage_required
        var orgReport = IssueReport.Create(
            Guid.NewGuid(), null, IssueTargetKind.Organization, null, null, null, Guid.NewGuid(),
            IssueType.SuspiciousActivity, "Suspicious org.", DateTimeOffset.UtcNow).Value;
        var orgService = new IssueReportingService(new InMemoryIssueRepo(orgReport), TimeProvider.System, offerModerationAction: new StubOfferModerationAction());
        var noOffer = await orgService.HideTargetOfferAsync(adminId, orgReport.Id, new HideOfferModerationRequest("Policy"), CancellationToken.None);
        Assert.True(noOffer.IsFailure);
        Assert.Equal("moderation.offer_linkage_required", noOffer.Error.Code);

        // 2. Offer-linked issue -> hides offer and transitions to ActionTaken
        var offerId = Guid.NewGuid();
        var offerReport = IssueReport.Create(
            Guid.NewGuid(), null, IssueTargetKind.Offer, offerId, null, null, Guid.NewGuid(),
            IssueType.UnsafeFood, "Spoiled food.", DateTimeOffset.UtcNow).Value;
        var repo = new InMemoryIssueRepo(offerReport);
        var actionStub = new StubOfferModerationAction();
        var service = new IssueReportingService(repo, TimeProvider.System, offerModerationAction: actionStub);

        var hidden = await service.HideTargetOfferAsync(adminId, offerReport.Id, new HideOfferModerationRequest("Confirmed food safety violation."), CancellationToken.None);
        Assert.True(hidden.IsSuccess);
        Assert.Equal(IssueStatus.ActionTaken, hidden.Value.Status);
        Assert.Equal(offerId, actionStub.HiddenOfferId);
        Assert.Single(repo.Audits);
        Assert.Equal("OfferHiddenByModeration", repo.Audits[0].Action);
    }
}
