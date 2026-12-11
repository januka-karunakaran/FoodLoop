using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Infrastructure;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

public sealed record VerificationEvidenceResponse(
    Guid Id,
    Guid OrganizationId,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    string Sha256Hex,
    DateTimeOffset UploadedAtUtc);

public sealed record EvidenceDownloadResult(
    Stream Content,
    string ContentType,
    string FileName);

public interface IVerificationEvidenceService
{
    Task<Result<VerificationEvidenceResponse>> UploadAsync(
        Guid organizationId,
        Guid actorAccountId,
        string fileName,
        string contentType,
        long fileSizeBytes,
        Stream content,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<VerificationEvidenceResponse>>> ListAsync(
        Guid organizationId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<EvidenceDownloadResult>> DownloadAsync(
        Guid organizationId,
        Guid evidenceId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages authorized upload, listing, and download of private organization verification documents.
/// </summary>
public sealed class VerificationEvidenceService(
    OrganizationsDbContext dbContext,
    IPrivateEvidenceStorage storage,
    IOrganizationAuditLogger auditLogger,
    TimeProvider timeProvider) : IVerificationEvidenceService
{
    public async Task<Result<VerificationEvidenceResponse>> UploadAsync(
        Guid organizationId,
        Guid actorAccountId,
        string fileName,
        string contentType,
        long fileSizeBytes,
        Stream content,
        CancellationToken cancellationToken)
    {
        var orgExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.Id == organizationId, cancellationToken);

        if (!orgExists)
        {
            return Result.Failure<VerificationEvidenceResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var canManage = await IsOwnerOrStaffAsync(organizationId, actorAccountId, cancellationToken);
        if (!canManage)
        {
            return Result.Failure<VerificationEvidenceResponse>(
                new Error("organizations.forbidden", "Only active organization owners or staff may upload verification evidence."));
        }

        if (fileSizeBytes <= 0 || fileSizeBytes > VerificationEvidence.MaxFileSizeBytes)
        {
            return Result.Failure<VerificationEvidenceResponse>(
                new Error("organizations.invalid_evidence_file", $"Evidence file must be between 1 byte and {VerificationEvidence.MaxFileSizeBytes / (1024 * 1024)} MiB."));
        }

        await using var buffered = new MemoryStream();
        await content.CopyToAsync(buffered, cancellationToken);

        if (buffered.Length == 0 || buffered.Length > VerificationEvidence.MaxFileSizeBytes)
        {
            return Result.Failure<VerificationEvidenceResponse>(
                new Error("organizations.invalid_evidence_file", $"Evidence file must be between 1 byte and {VerificationEvidence.MaxFileSizeBytes / (1024 * 1024)} MiB."));
        }

        var bytes = buffered.GetBuffer();
        var headerSpan = bytes.AsSpan(0, (int)Math.Min(16, buffered.Length));

        if (!VerificationEvidence.IsValidEvidenceFile(
                fileName,
                contentType,
                headerSpan,
                buffered.Length,
                out var sanitizedFileName,
                out var normalizedContentType,
                out var failureReason))
        {
            return Result.Failure<VerificationEvidenceResponse>(
                new Error("organizations.invalid_evidence_file", failureReason));
        }

        buffered.Position = 0;
        var evidenceId = Guid.NewGuid();
        var (storageKey, sha256Hex) = await storage.SaveAsync(organizationId, evidenceId, buffered, cancellationToken);

        var evidence = VerificationEvidence.Create(
            evidenceId,
            organizationId,
            actorAccountId,
            sanitizedFileName,
            normalizedContentType,
            buffered.Length,
            sha256Hex,
            storageKey,
            timeProvider.GetUtcNow());

        dbContext.VerificationEvidences.Add(evidence);
        auditLogger.Record(
            organizationId,
            OrganizationAuditEventType.EvidenceUploaded,
            actorAccountId,
            $"Uploaded verification evidence '{evidence.Id}' ({evidence.ContentType}, {evidence.FileSizeBytes} bytes).");
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(MapResponse(evidence));
    }

    public async Task<Result<IReadOnlyList<VerificationEvidenceResponse>>> ListAsync(
        Guid organizationId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        var orgExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.Id == organizationId, cancellationToken);

        if (!orgExists)
        {
            return Result.Failure<IReadOnlyList<VerificationEvidenceResponse>>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        if (!isAdministrator && !await IsOwnerOrStaffAsync(organizationId, actorAccountId, cancellationToken))
        {
            return Result.Failure<IReadOnlyList<VerificationEvidenceResponse>>(
                new Error("organizations.forbidden", "You are not authorized to access verification evidence for this organization."));
        }

        var items = await dbContext.VerificationEvidences
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId)
            .OrderByDescending(e => e.UploadedAtUtc)
            .Select(e => new VerificationEvidenceResponse(
                e.Id,
                e.OrganizationId,
                e.OriginalFileName,
                e.ContentType,
                e.FileSizeBytes,
                e.Sha256Hex,
                e.UploadedAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<VerificationEvidenceResponse>>(items);
    }

    public async Task<Result<EvidenceDownloadResult>> DownloadAsync(
        Guid organizationId,
        Guid evidenceId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        if (!isAdministrator && !await IsOwnerOrStaffAsync(organizationId, actorAccountId, cancellationToken))
        {
            return Result.Failure<EvidenceDownloadResult>(
                new Error("organizations.forbidden", "You are not authorized to download verification evidence for this organization."));
        }

        var evidence = await dbContext.VerificationEvidences
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.OrganizationId == organizationId && e.Id == evidenceId, cancellationToken);

        if (evidence is null)
        {
            return Result.Failure<EvidenceDownloadResult>(
                new Error("organizations.evidence_not_found", "Verification evidence was not found."));
        }

        var stream = await storage.OpenReadAsync(evidence.StorageKey, cancellationToken);
        if (stream is null)
        {
            return Result.Failure<EvidenceDownloadResult>(
                new Error("organizations.evidence_not_found", "Verification evidence file could not be located."));
        }

        return Result.Success(new EvidenceDownloadResult(stream, evidence.ContentType, evidence.OriginalFileName));
    }

    private Task<bool> IsOwnerOrStaffAsync(Guid organizationId, Guid actorAccountId, CancellationToken cancellationToken) =>
        dbContext.Memberships
            .AsNoTracking()
            .AnyAsync(
                m => m.OrganizationId == organizationId &&
                     m.AccountId == actorAccountId &&
                     m.Status == MembershipStatus.Active &&
                     (m.Role == OrganizationRole.Owner || m.Role == OrganizationRole.Staff),
                cancellationToken);

    private static VerificationEvidenceResponse MapResponse(VerificationEvidence evidence) =>
        new(
            evidence.Id,
            evidence.OrganizationId,
            evidence.OriginalFileName,
            evidence.ContentType,
            evidence.FileSizeBytes,
            evidence.Sha256Hex,
            evidence.UploadedAtUtc);
}
