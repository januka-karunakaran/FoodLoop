using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

public sealed record CreateOrganizationRequest(
    string Name,
    OrganizationType Type,
    string? RegistrationNumber = null);

public sealed record OrganizationSummaryResponse(
    Guid Id,
    string Name,
    OrganizationType Type,
    OrganizationVerificationStatus VerificationStatus,
    string? RegistrationNumber,
    OrganizationRole MyRole,
    DateTimeOffset CreatedAtUtc);

public sealed record UpdateOrganizationProfileRequest(
    string AddressLine1,
    string City,
    string District,
    string? PostalCode,
    string ContactPhone,
    string ContactEmail,
    string ServiceAreaDescription,
    double? Latitude = null,
    double? Longitude = null);

public sealed record OrganizationProfileResponse(
    Guid Id,
    string Name,
    OrganizationType Type,
    OrganizationVerificationStatus VerificationStatus,
    string? RegistrationNumber,
    string? AddressLine1,
    string? City,
    string? District,
    string? PostalCode,
    string? ContactPhone,
    string? ContactEmail,
    string? ServiceAreaDescription,
    double? Latitude,
    double? Longitude,
    bool HasCompleteProfileMetadata,
    string? VerificationNotes,
    DateTimeOffset UpdatedAtUtc,
    bool IsFlagged = false,
    string? FlagReason = null,
    DateTimeOffset? FlaggedAtUtc = null);

public sealed record AdminVerificationQueueItem(
    Guid Id,
    string Name,
    OrganizationType Type,
    OrganizationVerificationStatus VerificationStatus,
    string? City,
    string? District,
    DateTimeOffset? SubmittedAtUtc,
    int EvidenceCount);

public sealed record VerificationDecisionRequest(string? Notes = null);

public sealed record SuspendOrganizationRequest(string Reason);

public sealed record OrganizationMemberResponse(
    Guid Id,
    Guid OrganizationId,
    Guid AccountId,
    OrganizationRole Role,
    MembershipStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? RevokedAtUtc);

public sealed record OrganizationAuditEventResponse(
    Guid Id,
    Guid OrganizationId,
    OrganizationAuditEventType EventType,
    Guid? ActorAccountId,
    string Summary,
    DateTimeOffset OccurredAtUtc);

public interface IOrganizationService
{
    Task<Result<OrganizationSummaryResponse>> CreateAsync(
        Guid creatorAccountId,
        CreateOrganizationRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationSummaryResponse>> GetMyOrganizationsAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> UpdateProfileAsync(
        Guid organizationId,
        Guid actorAccountId,
        UpdateOrganizationProfileRequest request,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> GetByIdAsync(
        Guid organizationId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> SubmitForVerificationAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminVerificationQueueItem>> GetVerificationQueueAsync(
        OrganizationVerificationStatus? statusFilter,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> ApproveVerificationAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> RequestMoreInfoAsync(
        Guid organizationId,
        string notes,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> RejectVerificationAsync(
        Guid organizationId,
        string notes,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> SuspendOrganizationAsync(
        Guid organizationId,
        string reason,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> ReinstateOrganizationAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> FlagOrganizationAsync(
        Guid organizationId,
        string reason,
        CancellationToken cancellationToken);

    Task<Result<OrganizationProfileResponse>> ClearOrganizationFlagAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<OrganizationMemberResponse>>> ListMembersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<OrganizationMemberResponse>> RevokeMembershipAsync(
        Guid organizationId,
        Guid membershipId,
        Guid actorAccountId,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<OrganizationAuditEventResponse>>> GetAuditEventsAsync(
        Guid organizationId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages transactional organization creation and owner membership assignment.
/// </summary>
public sealed class OrganizationService(
    OrganizationsDbContext dbContext,
    IOrganizationAuditLogger auditLogger,
    TimeProvider timeProvider) : IOrganizationService
{
    public async Task<Result<OrganizationSummaryResponse>> CreateAsync(
        Guid creatorAccountId,
        CreateOrganizationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (creatorAccountId == Guid.Empty)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_actor", "Authenticated account identifier is required."));
        }

        Organization organization;
        try
        {
            organization = Organization.Create(
                request.Name,
                request.Type,
                creatorAccountId,
                request.RegistrationNumber,
                timeProvider.GetUtcNow());
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_input", ex.Message));
        }

        var duplicateExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.NormalizedName == organization.NormalizedName, cancellationToken);

        if (duplicateExists)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.duplicate_name", "An organization with this name already exists."));
        }

        var membership = OrganizationMembership.CreateOwner(
            organization.Id,
            creatorAccountId,
            organization.CreatedAtUtc);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Organizations.Add(organization);
            await dbContext.SaveChangesAsync(cancellationToken);

            dbContext.Memberships.Add(membership);
            auditLogger.Record(
                organization.Id,
                OrganizationAuditEventType.OrganizationCreated,
                creatorAccountId,
                $"Created {organization.Type} organization '{organization.Name}'.");
            await dbContext.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.conflict", "Organization or membership could not be created due to a conflict."));
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return Result.Success(new OrganizationSummaryResponse(
            organization.Id,
            organization.Name,
            organization.Type,
            organization.VerificationStatus,
            organization.RegistrationNumber,
            membership.Role,
            organization.CreatedAtUtc));
    }

    public async Task<IReadOnlyList<OrganizationSummaryResponse>> GetMyOrganizationsAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty)
        {
            return [];
        }

        return await (
            from membership in dbContext.Memberships.AsNoTracking()
            join organization in dbContext.Organizations.AsNoTracking()
                on membership.OrganizationId equals organization.Id
            where membership.AccountId == accountId && membership.Status == MembershipStatus.Active
            orderby organization.CreatedAtUtc descending
            select new OrganizationSummaryResponse(
                organization.Id,
                organization.Name,
                organization.Type,
                organization.VerificationStatus,
                organization.RegistrationNumber,
                membership.Role,
                organization.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<OrganizationProfileResponse>> UpdateProfileAsync(
        Guid organizationId,
        Guid actorAccountId,
        UpdateOrganizationProfileRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var organization = await dbContext.Organizations
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var membership = await dbContext.Memberships
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.OrganizationId == organizationId &&
                     m.AccountId == actorAccountId &&
                     m.Status == MembershipStatus.Active,
                cancellationToken);

        if (membership is null ||
            (membership.Role != OrganizationRole.Owner && membership.Role != OrganizationRole.Staff))
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.forbidden", "Only active organization owners or staff may update organization profile metadata."));
        }

        try
        {
            organization.UpdateProfile(
                request.AddressLine1,
                request.City,
                request.District,
                request.PostalCode,
                request.ContactPhone,
                request.ContactEmail,
                request.ServiceAreaDescription,
                request.Latitude,
                request.Longitude,
                timeProvider.GetUtcNow());
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.invalid_input", ex.Message));
        }

        auditLogger.Record(
            organizationId,
            OrganizationAuditEventType.ProfileUpdated,
            actorAccountId,
            $"Updated profile metadata for '{organization.City}, {organization.District}'.");
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(MapProfile(organization));
    }

    public async Task<Result<OrganizationProfileResponse>> GetByIdAsync(
        Guid organizationId,
        Guid actorAccountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        if (!isAdministrator)
        {
            var isActiveMember = await dbContext.Memberships
                .AsNoTracking()
                .AnyAsync(
                    m => m.OrganizationId == organizationId &&
                         m.AccountId == actorAccountId &&
                         m.Status == MembershipStatus.Active,
                    cancellationToken);

            if (!isActiveMember)
            {
                return Result.Failure<OrganizationProfileResponse>(
                    new Error("organizations.forbidden", "You are not authorized to view this organization's private profile."));
            }
        }

        return Result.Success(MapProfile(organization));
    }

    public async Task<Result<OrganizationProfileResponse>> SubmitForVerificationAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var membership = await dbContext.Memberships
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.OrganizationId == organizationId &&
                     m.AccountId == actorAccountId &&
                     m.Status == MembershipStatus.Active,
                cancellationToken);

        if (membership is null ||
            (membership.Role != OrganizationRole.Owner && membership.Role != OrganizationRole.Staff))
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.forbidden", "Only active organization owners or staff may submit an organization for verification."));
        }

        if (!organization.CanTransitionTo(OrganizationVerificationStatus.PendingReview))
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error(
                    "organizations.invalid_transition",
                    $"Cannot submit organization for verification from '{organization.VerificationStatus}' status."));
        }

        var hasEvidence = await dbContext.VerificationEvidences
            .AsNoTracking()
            .AnyAsync(e => e.OrganizationId == organizationId, cancellationToken);

        try
        {
            organization.SubmitForVerification(hasEvidence, timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.incomplete_submission", ex.Message));
        }

        auditLogger.Record(
            organizationId,
            OrganizationAuditEventType.VerificationSubmitted,
            actorAccountId,
            "Submitted organization for verification review.");
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(MapProfile(organization));
    }

    public async Task<IReadOnlyList<AdminVerificationQueueItem>> GetVerificationQueueAsync(
        OrganizationVerificationStatus? statusFilter,
        CancellationToken cancellationToken)
    {
        var effectiveStatus = statusFilter ?? OrganizationVerificationStatus.PendingReview;

        return await dbContext.Organizations
            .AsNoTracking()
            .Where(o => o.VerificationStatus == effectiveStatus)
            .OrderBy(o => o.SubmittedAtUtc ?? o.UpdatedAtUtc)
            .Select(o => new AdminVerificationQueueItem(
                o.Id,
                o.Name,
                o.Type,
                o.VerificationStatus,
                o.City,
                o.District,
                o.SubmittedAtUtc,
                dbContext.VerificationEvidences.Count(e => e.OrganizationId == o.Id)))
            .ToListAsync(cancellationToken);
    }

    public Task<Result<OrganizationProfileResponse>> ApproveVerificationAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.VerificationApproved,
            "Approved organization verification.",
            (org, now) => org.Approve(notes, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> RequestMoreInfoAsync(
        Guid organizationId,
        string notes,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.VerificationMoreInfoRequested,
            "Requested additional verification evidence.",
            (org, now) => org.RequestMoreInfo(notes, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> RejectVerificationAsync(
        Guid organizationId,
        string notes,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.VerificationRejected,
            "Rejected organization verification.",
            (org, now) => org.Reject(notes, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> SuspendOrganizationAsync(
        Guid organizationId,
        string reason,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.OrganizationSuspended,
            "Suspended organization marketplace eligibility.",
            (org, now) => org.Suspend(reason, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> ReinstateOrganizationAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.OrganizationReinstated,
            "Reinstated organization marketplace eligibility.",
            (org, now) => org.Reinstate(notes, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> FlagOrganizationAsync(
        Guid organizationId,
        string reason,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.OrganizationFlagged,
            $"Flagged organization for moderation review: {reason?.Trim()}",
            (org, now) => org.Flag(reason!, now),
            cancellationToken);

    public Task<Result<OrganizationProfileResponse>> ClearOrganizationFlagAsync(
        Guid organizationId,
        string? notes,
        CancellationToken cancellationToken) =>
        ApplyVerificationTransitionAsync(
            organizationId,
            OrganizationAuditEventType.OrganizationFlagCleared,
            string.IsNullOrWhiteSpace(notes) ? "Cleared organization moderation flag." : $"Cleared organization flag: {notes.Trim()}",
            (org, now) => org.ClearFlag(now),
            cancellationToken);

    public async Task<Result<IReadOnlyList<OrganizationMemberResponse>>> ListMembersAsync(
        Guid organizationId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var orgExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.Id == organizationId, cancellationToken);

        if (!orgExists)
        {
            return Result.Failure<IReadOnlyList<OrganizationMemberResponse>>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var canViewMembers = await dbContext.Memberships
            .AsNoTracking()
            .AnyAsync(
                m => m.OrganizationId == organizationId &&
                     m.AccountId == actorAccountId &&
                     m.Status == MembershipStatus.Active &&
                     (m.Role == OrganizationRole.Owner || m.Role == OrganizationRole.Staff),
                cancellationToken);

        if (!canViewMembers)
        {
            return Result.Failure<IReadOnlyList<OrganizationMemberResponse>>(
                new Error("organizations.forbidden", "Only active organization owners or staff may view members."));
        }

        var members = await dbContext.Memberships
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId)
            .OrderBy(m => m.CreatedAtUtc)
            .Select(m => new OrganizationMemberResponse(
                m.Id,
                m.OrganizationId,
                m.AccountId,
                m.Role,
                m.Status,
                m.CreatedAtUtc,
                m.RevokedAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<OrganizationMemberResponse>>(members);
    }

    public async Task<Result<OrganizationMemberResponse>> RevokeMembershipAsync(
        Guid organizationId,
        Guid membershipId,
        Guid actorAccountId,
        CancellationToken cancellationToken)
    {
        var orgExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.Id == organizationId, cancellationToken);

        if (!orgExists)
        {
            return Result.Failure<OrganizationMemberResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var isOwner = await dbContext.Memberships
            .AsNoTracking()
            .AnyAsync(
                m => m.OrganizationId == organizationId &&
                     m.AccountId == actorAccountId &&
                     m.Status == MembershipStatus.Active &&
                     m.Role == OrganizationRole.Owner,
                cancellationToken);

        if (!isOwner)
        {
            return Result.Failure<OrganizationMemberResponse>(
                new Error("organizations.forbidden", "Only active organization owners may revoke staff or collector memberships."));
        }

        var membership = await dbContext.Memberships
            .SingleOrDefaultAsync(
                m => m.Id == membershipId && m.OrganizationId == organizationId,
                cancellationToken);

        if (membership is null)
        {
            return Result.Failure<OrganizationMemberResponse>(
                new Error("organizations.membership_not_found", "Membership was not found in this organization."));
        }

        try
        {
            membership.Revoke(actorAccountId, timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<OrganizationMemberResponse>(
                new Error("organizations.invalid_transition", ex.Message));
        }

        auditLogger.Record(
            organizationId,
            OrganizationAuditEventType.MembershipRevoked,
            actorAccountId,
            $"Revoked {membership.Role} membership '{membership.Id}'.");
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success(new OrganizationMemberResponse(
            membership.Id,
            membership.OrganizationId,
            membership.AccountId,
            membership.Role,
            membership.Status,
            membership.CreatedAtUtc,
            membership.RevokedAtUtc));
    }

    public async Task<Result<IReadOnlyList<OrganizationAuditEventResponse>>> GetAuditEventsAsync(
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
            return Result.Failure<IReadOnlyList<OrganizationAuditEventResponse>>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        if (!isAdministrator)
        {
            var isOwner = await dbContext.Memberships
                .AsNoTracking()
                .AnyAsync(
                    m => m.OrganizationId == organizationId &&
                         m.AccountId == actorAccountId &&
                         m.Status == MembershipStatus.Active &&
                         m.Role == OrganizationRole.Owner,
                    cancellationToken);

            if (!isOwner)
            {
                return Result.Failure<IReadOnlyList<OrganizationAuditEventResponse>>(
                    new Error("organizations.forbidden", "Only active organization owners or administrators may view audit events."));
            }
        }

        var events = await dbContext.AuditEvents
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId)
            .OrderBy(e => e.OccurredAtUtc)
            .Select(e => new OrganizationAuditEventResponse(
                e.Id,
                e.OrganizationId,
                e.EventType,
                e.ActorAccountId,
                e.Summary,
                e.OccurredAtUtc))
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<OrganizationAuditEventResponse>>(events);
    }

    private async Task<Result<OrganizationProfileResponse>> ApplyVerificationTransitionAsync(
        Guid organizationId,
        OrganizationAuditEventType auditEventType,
        string auditSummary,
        Action<Organization, DateTimeOffset> transition,
        CancellationToken cancellationToken)
    {
        var organization = await dbContext.Organizations
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        try
        {
            transition(organization, timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.invalid_transition", ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<OrganizationProfileResponse>(
                new Error("organizations.invalid_input", ex.Message));
        }

        auditLogger.Record(organizationId, auditEventType, null, auditSummary);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Result.Success(MapProfile(organization));
    }

    private static OrganizationProfileResponse MapProfile(Organization org) =>
        new(
            org.Id,
            org.Name,
            org.Type,
            org.VerificationStatus,
            org.RegistrationNumber,
            org.AddressLine1,
            org.City,
            org.District,
            org.PostalCode,
            org.ContactPhone,
            org.ContactEmail,
            org.ServiceAreaDescription,
            org.Latitude,
            org.Longitude,
            org.HasCompleteProfileMetadata,
            org.VerificationNotes,
            org.UpdatedAtUtc,
            org.IsFlagged,
            org.FlagReason,
            org.FlaggedAtUtc);
}
