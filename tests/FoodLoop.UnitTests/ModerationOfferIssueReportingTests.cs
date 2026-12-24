using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ModerationOfferIssueReportingTests
{
    private sealed class InMemoryIssueRepo : IIssueReportRepository
    {
        public List<IssueReport> Reports { get; } = [];

        public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult(Reports.FirstOrDefault(r => r.Id == issueId));

        public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(Reports.Any(r =>
                r.ReporterAccountId == reporterAccountId
                && r.OfferId == offerId
                && r.TargetKind == IssueTargetKind.Offer
                && (r.Status == IssueStatus.Open || r.Status == IssueStatus.UnderReview)));

        public Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
            => Task.FromResult(Reports.Count(r => r.ReporterAccountId == reporterAccountId && r.CreatedAtUtc >= sinceUtc));

        public Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken)
            => Task.FromResult<IssueEvidence?>(null);

        public Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(IssueStatus? status, IssueType? issueType, IssueTargetKind? targetKind, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<IssueReport>, int)>((Reports, Reports.Count));

        public Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult<(IssueReport, IReadOnlyList<IssueEvidence>, IReadOnlyList<IssueAuditRecord>)?>(null);

        public Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result<T>> ExecuteWithRowLockAsync<T>(Guid issueId, Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action, CancellationToken cancellationToken)
            => Task.FromResult(Result.Failure<T>(new Error("moderation.not_found", "Not found.")));

        public Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
        {
            Reports.Add(report);
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class FakeOfferReader(Dictionary<Guid, OfferIssueContext> offers) : IOfferIssueContextReader
    {
        public Task<OfferIssueContext?> GetOfferContextAsync(Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(offers.TryGetValue(offerId, out var ctx) ? ctx : null);
    }

    [Fact]
    public async Task ReportOfferIssue_EnforcesVisibility_DuplicateGuard_AndRateLimit()
    {
        var donorOrgId = Guid.NewGuid();
        var draftOfferId = Guid.NewGuid();
        var visibleOffers = Enumerable.Range(0, 6)
            .Select(_ => new OfferIssueContext(Guid.NewGuid(), donorOrgId, true))
            .ToList();

        var map = visibleOffers.ToDictionary(o => o.OfferId);
        map[draftOfferId] = new OfferIssueContext(draftOfferId, donorOrgId, false);

        var repo = new InMemoryIssueRepo();
        var service = new IssueReportingService(repo, TimeProvider.System, offerReader: new FakeOfferReader(map));
        var reporter = Guid.NewGuid();

        // 1. Draft/non-visible offer -> moderation.offer_not_visible
        var draftRes = await service.ReportOfferIssueAsync(
            reporter,
            draftOfferId,
            new ReportOfferIssueRequest(IssueType.UnsafeFood, "Invisible draft."),
            CancellationToken.None);
        Assert.True(draftRes.IsFailure);
        Assert.Equal("moderation.offer_not_visible", draftRes.Error.Code);

        // 2. First report on visible offer -> succeeds
        var first = await service.ReportOfferIssueAsync(
            reporter,
            visibleOffers[0].OfferId,
            new ReportOfferIssueRequest(IssueType.InaccurateListing, "Misleading photo."),
            CancellationToken.None);
        Assert.True(first.IsSuccess);

        // 3. Duplicate open report on same offer -> moderation.duplicate_open_report
        var dup = await service.ReportOfferIssueAsync(
            reporter,
            visibleOffers[0].OfferId,
            new ReportOfferIssueRequest(IssueType.SuspiciousActivity, "Duplicate."),
            CancellationToken.None);
        Assert.True(dup.IsFailure);
        Assert.Equal("moderation.duplicate_open_report", dup.Error.Code);

        // 4. Fill up to 5 reports in window -> 6th hits rate limit
        for (var i = 1; i < IssueReportingService.MaxReportsPerWindow; i++)
        {
            var ok = await service.ReportOfferIssueAsync(
                reporter,
                visibleOffers[i].OfferId,
                new ReportOfferIssueRequest(IssueType.SuspiciousActivity, $"Report {i}"),
                CancellationToken.None);
            Assert.True(ok.IsSuccess);
        }

        var rateLimited = await service.ReportOfferIssueAsync(
            reporter,
            visibleOffers[5].OfferId,
            new ReportOfferIssueRequest(IssueType.UnsafeFood, "Over rate limit."),
            CancellationToken.None);
        Assert.True(rateLimited.IsFailure);
        Assert.Equal("moderation.rate_limit_exceeded", rateLimited.Error.Code);
    }
}
