using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ModerationHandoverIssueReportingTests
{
    private sealed class InMemoryIssueRepo : IIssueReportRepository
    {
        public List<IssueReport> Reports { get; } = [];
        public List<IssueAuditRecord> Audits { get; } = [];

        public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult(Reports.FirstOrDefault(r => r.Id == issueId));

        public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(Reports.Any(r => r.ReporterAccountId == reporterAccountId && r.OfferId == offerId && (r.Status == IssueStatus.Open || r.Status == IssueStatus.UnderReview)));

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
            Audits.Add(auditRecord);
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class FakePickupReader(PickupIssueContext context) : IPickupIssueContextReader
    {
        public Task<PickupIssueContext?> GetPickupContextAsync(Guid pickupId, CancellationToken cancellationToken)
            => Task.FromResult<PickupIssueContext?>(context.PickupId == pickupId ? context : null);
    }

    private sealed class DonorGuard(Guid orgId, Guid memberId) : IDonorOrganizationGuard
    {
        public Task<DonorOfferAccessResult> CheckDraftAccessAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(donorOrganizationId == orgId && actorAccountId == memberId
                ? new DonorOfferAccessResult(DonorOfferAccessStatus.Allowed)
                : new DonorOfferAccessResult(DonorOfferAccessStatus.Forbidden));

        public Task<DonorOfferAccessResult> CheckPublishEligibilityAsync(Guid donorOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
    }

    private sealed class RecipientGuard(Guid orgId, Guid memberId) : IRecipientOrganizationGuard
    {
        public Task<RecipientDiscoveryAccessResult> CheckDiscoveryAccessAsync(Guid recipientOrganizationId, Guid actorAccountId, CancellationToken cancellationToken)
            => Task.FromResult(recipientOrganizationId == orgId && actorAccountId == memberId
                ? new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Allowed)
                : new RecipientDiscoveryAccessResult(RecipientDiscoveryAccessStatus.Forbidden));
    }

    [Fact]
    public async Task ReportHandoverIssue_EnforcesOrganizationOwnership_AndSetsTargetOrganization()
    {
        var donorOrgId = Guid.NewGuid();
        var recOrgId = Guid.NewGuid();
        var donorUser = Guid.NewGuid();
        var recUser = Guid.NewGuid();
        var outsider = Guid.NewGuid();
        var pickupContext = new PickupIssueContext(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), donorOrgId, recOrgId);

        var repo = new InMemoryIssueRepo();
        var service = new IssueReportingService(
            repo,
            TimeProvider.System,
            new FakePickupReader(pickupContext),
            new DonorGuard(donorOrgId, donorUser),
            new RecipientGuard(recOrgId, recUser));

        // 1. Outsider denied -> moderation.forbidden
        var denied = await service.ReportHandoverIssueAsync(
            outsider,
            pickupContext.PickupId,
            new ReportHandoverIssueRequest(IssueType.NoShow, "No one arrived."),
            CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal("moderation.forbidden", denied.Error.Code);

        // 2. Donor reports NoShow -> target is recipient org
        var donorReport = await service.ReportHandoverIssueAsync(
            donorUser,
            pickupContext.PickupId,
            new ReportHandoverIssueRequest(IssueType.NoShow, "Collector never arrived."),
            CancellationToken.None);
        Assert.True(donorReport.IsSuccess);
        Assert.Equal(donorOrgId, donorReport.Value.ReporterOrganizationId);
        Assert.Equal(recOrgId, donorReport.Value.TargetOrganizationId);

        // 3. Recipient reports PackagingDamage -> target is donor org
        var recReport = await service.ReportHandoverIssueAsync(
            recUser,
            pickupContext.PickupId,
            new ReportHandoverIssueRequest(IssueType.PackagingDamage, "Containers crushed."),
            CancellationToken.None);
        Assert.True(recReport.IsSuccess);
        Assert.Equal(recOrgId, recReport.Value.ReporterOrganizationId);
        Assert.Equal(donorOrgId, recReport.Value.TargetOrganizationId);

        // 4. Scoped GetIssueByIdAsync denies outsider, allows reporter & admin
        Assert.Equal("moderation.forbidden", (await service.GetIssueByIdAsync(outsider, donorReport.Value.Id, false, CancellationToken.None)).Error.Code);
        Assert.True((await service.GetIssueByIdAsync(donorUser, donorReport.Value.Id, false, CancellationToken.None)).IsSuccess);
        Assert.True((await service.GetIssueByIdAsync(outsider, donorReport.Value.Id, true, CancellationToken.None)).IsSuccess);
    }
}
