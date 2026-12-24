using System.Security.Cryptography;
using FoodLoop.Modules.Moderation.Application;
using FoodLoop.Modules.Moderation.Domain;
using FoodLoop.Modules.Moderation.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ModerationIssueEvidenceIsolationTests
{
    private sealed class InMemoryIssueRepo(IssueReport report) : IIssueReportRepository
    {
        public List<IssueEvidence> Evidences { get; } = [];

        public Task<IssueReport?> FindByIdAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult<IssueReport?>(report.Id == issueId ? report : null);

        public Task<bool> ExistsOpenReportByReporterForOfferAsync(Guid reporterAccountId, Guid offerId, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task<int> CountRecentReportsByReporterAsync(Guid reporterAccountId, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<IssueEvidence?> FindEvidenceByIdAsync(Guid issueId, Guid evidenceId, CancellationToken cancellationToken)
            => Task.FromResult(Evidences.FirstOrDefault(e => e.Id == evidenceId && e.IssueReportId == issueId));

        public Task<(IReadOnlyList<IssueReport> Items, int TotalCount)> QueryQueueAsync(IssueStatus? status, IssueType? issueType, IssueTargetKind? targetKind, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<IssueReport>, int)>(([report], 1));

        public Task<(IssueReport Report, IReadOnlyList<IssueEvidence> Evidences, IReadOnlyList<IssueAuditRecord> Audits)?> GetDetailAsync(Guid issueId, CancellationToken cancellationToken)
            => Task.FromResult<(IssueReport, IReadOnlyList<IssueEvidence>, IReadOnlyList<IssueAuditRecord>)?>(null);

        public Task<Result> CreateAsync(IssueReport r, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public Task<Result> AddEvidenceAsync(IssueEvidence evidence, IssueAuditRecord auditRecord, CancellationToken cancellationToken)
        {
            Evidences.Add(evidence);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<T>> ExecuteWithRowLockAsync<T>(Guid issueId, Func<IssueReport, CancellationToken, Task<Result<(T Value, IssueAuditRecord Audit)>>> action, CancellationToken cancellationToken)
            => Task.FromResult(Result.Failure<T>(new Error("moderation.not_found", "Not found.")));
    }

    private sealed class InMemoryPrivateStorage : IPrivateObjectStorage
    {
        public Dictionary<string, (byte[] Bytes, string ContentType)> Objects { get; } = [];

        public async Task<StoredObjectDescriptor> PutPrivateObjectAsync(string objectKey, Stream content, string contentType, CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, cancellationToken);
            var bytes = ms.ToArray();
            Objects[objectKey] = (bytes, contentType);
            return new StoredObjectDescriptor(objectKey, "private", contentType, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), DateTimeOffset.UtcNow);
        }

        public Task<StoredObjectContent?> GetPrivateObjectAsync(string objectKey, CancellationToken cancellationToken = default)
        {
            if (!Objects.TryGetValue(objectKey, out var entry))
            {
                return Task.FromResult<StoredObjectContent?>(null);
            }

            return Task.FromResult<StoredObjectContent?>(new StoredObjectContent(
                new MemoryStream(entry.Bytes), entry.ContentType, entry.Bytes.Length, Convert.ToHexStringLower(SHA256.HashData(entry.Bytes))));
        }

        public Task<bool> DeletePrivateObjectAsync(string objectKey, CancellationToken cancellationToken = default)
            => Task.FromResult(Objects.Remove(objectKey));

        public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken = default)
            => Task.FromResult(Objects.ContainsKey(objectKey));

        public Task<Uri> CreatePresignedReadUrlAsync(string objectKey, TimeSpan lifetime, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task EvidenceAttachmentAndRetrieval_EnforcesMagicBytes_AndStrictIsolation()
    {
        var reporter = Guid.NewGuid();
        var outsider = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var report = IssueReport.Create(
            reporter, null, IssueTargetKind.Offer, Guid.NewGuid(), null, null, Guid.NewGuid(),
            IssueType.UnsafeFood, "Spoiled food.", DateTimeOffset.UtcNow).Value;

        var repo = new InMemoryIssueRepo(report);
        var storage = new InMemoryPrivateStorage();
        var service = new IssueReportingService(repo, TimeProvider.System, objectStorage: storage);

        // 1. Spoofed PDF magic bytes rejected
        using var badStream = new MemoryStream("NOTAPDF"u8.ToArray());
        var bad = await service.AttachEvidenceAsync(reporter, report.Id, false, "fake.pdf", "application/pdf", badStream, badStream.Length, CancellationToken.None);
        Assert.True(bad.IsFailure);
        Assert.Equal("moderation.invalid_evidence_file", bad.Error.Code);

        // 2. Outsider cannot attach evidence -> moderation.forbidden
        var validPdf = "%PDF-1.7\n1 0 obj\n<<>>\nendobj\n"u8.ToArray();
        using var outsiderStream = new MemoryStream(validPdf);
        var unauthAttach = await service.AttachEvidenceAsync(outsider, report.Id, false, "photo.pdf", "application/pdf", outsiderStream, validPdf.Length, CancellationToken.None);
        Assert.True(unauthAttach.IsFailure);
        Assert.Equal("moderation.forbidden", unauthAttach.Error.Code);

        // 3. Reporter attaches valid PDF -> stored privately
        using var okStream = new MemoryStream(validPdf);
        var attached = await service.AttachEvidenceAsync(reporter, report.Id, false, "proof.pdf", "application/pdf", okStream, validPdf.Length, CancellationToken.None);
        Assert.True(attached.IsSuccess);

        // 4. Outsider cannot retrieve evidence; reporter & admin can
        var unauthGet = await service.GetEvidenceContentAsync(outsider, report.Id, attached.Value.Id, false, CancellationToken.None);
        Assert.True(unauthGet.IsFailure);
        Assert.Equal("moderation.forbidden", unauthGet.Error.Code);

        var reporterGet = await service.GetEvidenceContentAsync(reporter, report.Id, attached.Value.Id, false, CancellationToken.None);
        Assert.True(reporterGet.IsSuccess);
        await reporterGet.Value.ObjectContent.DisposeAsync();

        var adminGet = await service.GetEvidenceContentAsync(admin, report.Id, attached.Value.Id, true, CancellationToken.None);
        Assert.True(adminGet.IsSuccess);
        await adminGet.Value.ObjectContent.DisposeAsync();
    }
}
