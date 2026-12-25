using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ModerationOrganizationSuspensionAndFlagTests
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

    private sealed class StubOrgModerationService : IOrganizationModerationService
    {
        public Guid? SuspendedOrgId { get; private set; }
        public string? Reason { get; private set; }

        public Task<Result> SuspendOrganizationByModerationAsync(Guid organizationId, string reason, Guid adminAccountId, CancellationToken cancellationToken)
        {
            SuspendedOrgId = organizationId;
            Reason = reason;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> FlagOrganizationAsync(Guid organizationId, string reason, Guid adminAccountId, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result> ClearOrganizationFlagAsync(Guid organizationId, string? notes, Guid adminAccountId, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }

    [Fact]
    public void Organization_FlagAndClearFlag_UpdateModerationFlagsCorrectly()
    {
        var now = new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);
        var org = Organization.Create("Flagged Bakery", OrganizationType.Donor, Guid.NewGuid(), "REG-FLAG-1", now);

        Assert.False(org.IsFlagged);
        Assert.Throws<InvalidOperationException>(() => org.ClearFlag(now));

        org.Flag("Repeated food safety complaints.", now);
        Assert.True(org.IsFlagged);
        Assert.Equal("Repeated food safety complaints.", org.FlagReason);
        Assert.Equal(now, org.FlaggedAtUtc);

        org.ClearFlag(now.AddHours(1));
        Assert.False(org.IsFlagged);
        Assert.Null(org.FlagReason);
        Assert.Null(org.FlaggedAtUtc);
    }

    [Fact]
    public async Task SuspendTargetOrganization_SuspendsTargetOrg_AndTransitionsIssueToActionTaken()
    {
        var adminId = Guid.NewGuid();
        var targetOrgId = Guid.NewGuid();
        var report = IssueReport.Create(
            Guid.NewGuid(), null, IssueTargetKind.Organization, null, null, null, targetOrgId,
            IssueType.SuspiciousActivity, "Repeated no-shows.", DateTimeOffset.UtcNow).Value;

        var repo = new InMemoryIssueRepo(report);
        var orgMod = new StubOrgModerationService();
        var service = new IssueReportingService(repo, TimeProvider.System, organizationModeration: orgMod);

        var res = await service.SuspendTargetOrganizationAsync(
            adminId,
            report.Id,
            new SuspendOrganizationModerationRequest("Confirmed repeated safety violations."),
            CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.Equal(IssueStatus.ActionTaken, res.Value.Status);
        Assert.Equal(targetOrgId, orgMod.SuspendedOrgId);
        Assert.Single(repo.Audits);
        Assert.Equal("OrganizationSuspendedByModeration", repo.Audits[0].Action);
    }
}
