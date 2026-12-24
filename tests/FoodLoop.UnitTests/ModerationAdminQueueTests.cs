using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;

namespace FoodLoop.UnitTests;

public sealed class ModerationAdminQueueTests
{
    private sealed class InMemoryQueueRepo(
        List<IssueReport> reports,
        List<IssueEvidence> evidences,
        List<IssueAuditRecord> audits) : IIssueReportRepository
    {
        public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult(reports.FirstOrDefault(r => r.Id == issueId));

        public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken)
            => Task.FromResult(evidences.FirstOrDefault(e => e.Id == evidenceId && e.IssueReportId == issueId));

        public Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(
            IssueStatus? status,
            IssueType? issueType,
            IssueTargetKind? targetKind,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            var q = reports.AsEnumerable();
            if (status.HasValue) q = q.Where(r => r.Status == status.Value);
            if (issueType.HasValue) q = q.Where(r => r.IssueType == issueType.Value);
            if (targetKind.HasValue) q = q.Where(r => r.TargetKind == targetKind.Value);

            var ordered = q.OrderByDescending(r => r.CreatedAtUtc).ToList();
            return Task.FromResult<(IReadOnlyList<IssueReport>, int)>((ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), ordered.Count));
        }

        public Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(
            Guid issueId,
            CancellationToken cancellationToken)
        {
            var report = reports.FirstOrDefault(r => r.Id == issueId);
            if (report is null) return Task.FromResult<(IssueReport, IReadOnlyList<IssueEvidence>, IReadOnlyList<IssueAuditRecord>)?>(null);
            return Task.FromResult<(IssueReport, IReadOnlyList<IssueEvidence>, IReadOnlyList<IssueAuditRecord>)?>(
                (report, evidences.Where(e => e.IssueReportId == issueId).ToList(), audits.Where(a => a.IssueReportId == issueId).ToList()));
        }

        public Task<Result> CreateAsync(IssueReport report, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result<T>> ExecuteWithRowLockAsync<T>(Guid issueId, Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action, CancellationToken cancellationToken)
            => Task.FromResult(Result.Failure<T>(new Error("moderation.not_found", "Not found.")));
    }

    [Fact]
    public async Task AdminQueueAndDetail_FilterCorrectly_AndReturnFullAuditTrail()
    {
        var now = new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
        var r1 = IssueReport.Create(Guid.NewGuid(), null, IssueTargetKind.Offer, Guid.NewGuid(), null, null, Guid.NewGuid(), IssueType.UnsafeFood, "Spoiled", now).Value;
        var r2 = IssueReport.Create(Guid.NewGuid(), Guid.NewGuid(), IssueTargetKind.Pickup, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), IssueType.NoShow, "No show", now.AddMinutes(1)).Value;
        var audit = IssueAuditRecord.Create(r2.Id, r2.ReporterAccountId, "HandoverIssueReported", null, IssueStatus.Open, "Reported", now.AddMinutes(1));

        var service = new IssueReportingService(new InMemoryQueueRepo([r1, r2], [], [audit]), TimeProvider.System);

        var filtered = await service.GetAdminQueueAsync(new AdminIssueQueueFilter(IssueStatus.Open, IssueType.NoShow, IssueTargetKind.Pickup), CancellationToken.None);
        Assert.True(filtered.IsSuccess);
        Assert.Equal(1, filtered.Value.TotalCount);
        Assert.Equal(r2.Id, filtered.Value.Items[0].Id);

        var detail = await service.GetAdminIssueDetailAsync(r2.Id, CancellationToken.None);
        Assert.True(detail.IsSuccess);
        Assert.Equal(r2.Id, detail.Value.Report.Id);
        Assert.Single(detail.Value.Audits);
    }
}
