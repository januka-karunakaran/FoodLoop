using System.Security.Cryptography;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FoodLoop.Modules.Organizations.Application;

public sealed record CreateOrganizationInvitationRequest(
    string InvitedEmail,
    OrganizationRole Role);

public sealed record AcceptOrganizationInvitationRequest(string Token);

public sealed record InvitationSummaryResponse(
    Guid Id,
    Guid OrganizationId,
    string InvitedEmail,
    OrganizationRole Role,
    DateTimeOffset ExpiresAtUtc);

public interface IOrganizationInvitationSender
{
    Task SendInvitationAsync(
        Guid organizationId,
        string organizationName,
        string invitedEmail,
        OrganizationRole role,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken);
}

public sealed class LoggingOrganizationInvitationSender(
    ILogger<LoggingOrganizationInvitationSender> logger) : IOrganizationInvitationSender
{
    public Task SendInvitationAsync(
        Guid organizationId,
        string organizationName,
        string invitedEmail,
        OrganizationRole role,
        string rawToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Organization invitation created for organization {OrganizationId} ({OrganizationName}) with role {Role} expiring at {ExpiresAtUtc}.",
            organizationId,
            organizationName,
            role,
            expiresAtUtc);
        return Task.CompletedTask;
    }
}

public interface IOrganizationInvitationService
{
    Task<Result<InvitationSummaryResponse>> CreateInvitationAsync(
        Guid organizationId,
        Guid actorAccountId,
        CreateOrganizationInvitationRequest request,
        CancellationToken cancellationToken);

    Task<Result<OrganizationSummaryResponse>> AcceptInvitationAsync(
        string rawToken,
        Guid actorAccountId,
        string actorEmail,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages single-use organization staff and collector invitations and atomic membership acceptance.
/// </summary>
public sealed class OrganizationInvitationService(
    OrganizationsDbContext dbContext,
    IOrganizationInvitationSender invitationSender,
    IOrganizationAuditLogger auditLogger,
    TimeProvider timeProvider) : IOrganizationInvitationService
{
    private static readonly TimeSpan DefaultInvitationLifetime = TimeSpan.FromDays(7);

    public async Task<Result<InvitationSummaryResponse>> CreateInvitationAsync(
        Guid organizationId,
        Guid actorAccountId,
        CreateOrganizationInvitationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var organization = await dbContext.Organizations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<InvitationSummaryResponse>(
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
            return Result.Failure<InvitationSummaryResponse>(
                new Error("organizations.forbidden", "Only active organization owners may issue staff or collector invitations."));
        }

        var rawToken = GenerateUrlSafeToken();
        OrganizationInvitation invitation;
        try
        {
            invitation = OrganizationInvitation.Create(
                organizationId,
                request.InvitedEmail,
                request.Role,
                rawToken,
                actorAccountId,
                timeProvider.GetUtcNow(),
                DefaultInvitationLifetime);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<InvitationSummaryResponse>(
                new Error("organizations.invalid_input", ex.Message));
        }

        dbContext.Invitations.Add(invitation);
        auditLogger.Record(
            organizationId,
            OrganizationAuditEventType.InvitationIssued,
            actorAccountId,
            $"Issued {invitation.Role} invitation '{invitation.Id}'.");
        await dbContext.SaveChangesAsync(cancellationToken);

        await invitationSender.SendInvitationAsync(
            organization.Id,
            organization.Name,
            invitation.InvitedEmail,
            invitation.Role,
            rawToken,
            invitation.ExpiresAtUtc,
            cancellationToken);

        return Result.Success(new InvitationSummaryResponse(
            invitation.Id,
            invitation.OrganizationId,
            invitation.InvitedEmail,
            invitation.Role,
            invitation.ExpiresAtUtc));
    }

    public async Task<Result<OrganizationSummaryResponse>> AcceptInvitationAsync(
        string rawToken,
        Guid actorAccountId,
        string actorEmail,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || actorAccountId == Guid.Empty || string.IsNullOrWhiteSpace(actorEmail))
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_invitation", "Invitation token and authenticated user identity are required."));
        }

        var tokenHash = OrganizationInvitation.HashToken(rawToken);
        var invitation = await dbContext.Invitations
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);

        if (invitation is null)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_invitation", "Invitation token is invalid."));
        }

        var now = timeProvider.GetUtcNow();

        if (invitation.AcceptedAtUtc.HasValue)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invitation_already_accepted", "Invitation token has already been used."));
        }

        if (invitation.RevokedAtUtc.HasValue)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invitation_revoked", "Invitation token has been revoked."));
        }

        if (invitation.ExpiresAtUtc <= now)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invitation_expired", "Invitation token has expired."));
        }

        if (!string.Equals(invitation.NormalizedInvitedEmail, OrganizationInvitation.NormalizeEmail(actorEmail), StringComparison.Ordinal))
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invitation_wrong_identity", "This invitation was issued for a different email address."));
        }

        var organization = await dbContext.Organizations
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == invitation.OrganizationId, cancellationToken);

        if (organization is null)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.not_found", "Organization was not found."));
        }

        var existingMembership = await dbContext.Memberships
            .AsNoTracking()
            .AnyAsync(
                m => m.OrganizationId == invitation.OrganizationId && m.AccountId == actorAccountId,
                cancellationToken);

        if (existingMembership)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.conflict", "Account is already associated with this organization."));
        }

        invitation.Accept(actorAccountId, actorEmail, now);

        var membership = OrganizationMembership.CreateMember(
            invitation.OrganizationId,
            actorAccountId,
            invitation.Role,
            invitation.InvitedByAccountId,
            now);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Memberships.Add(membership);
            auditLogger.Record(
                invitation.OrganizationId,
                OrganizationAuditEventType.InvitationAccepted,
                actorAccountId,
                $"Accepted invitation '{invitation.Id}' with role {membership.Role}.");
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.conflict", "Membership could not be created due to a conflict."));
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

    private static string GenerateUrlSafeToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
