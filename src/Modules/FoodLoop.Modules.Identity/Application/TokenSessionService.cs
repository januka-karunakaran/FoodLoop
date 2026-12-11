using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Identity.Application;

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record AuthTokenPairResponse(
    Guid AccountId,
    string Email,
    string FullName,
    PlatformRole Role,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAtUtc,
    Guid SessionFamilyId);

public interface ITokenSessionService
{
    Task<AuthTokenPairResponse> IssueSessionAsync(UserAccount account, CancellationToken cancellationToken);

    Task<Result<AuthTokenPairResponse>> RefreshAsync(string rawRefreshToken, CancellationToken cancellationToken);

    Task RevokeSessionFamilyAsync(
        Guid familyId,
        Guid userAccountId,
        string reason,
        CancellationToken cancellationToken);

    Task RevokeAllUserSessionsAsync(
        Guid userAccountId,
        string reason,
        CancellationToken cancellationToken);

    Task<bool> IsSessionActiveAsync(
        Guid familyId,
        Guid userAccountId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages refresh token issuance, single-use rotation, and family-wide revocation on reuse detection.
/// </summary>
public sealed class TokenSessionService(
    IdentityDbContext dbContext,
    IJwtTokenService jwtTokenService,
    IAuthAuditLogger auditLogger,
    IOptions<JwtTokenOptions> jwtOptions,
    TimeProvider timeProvider) : ITokenSessionService
{
    public async Task<AuthTokenPairResponse> IssueSessionAsync(
        UserAccount account,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var refreshLifetime = TimeSpan.FromDays(jwtOptions.Value.RefreshTokenDays);

        var (session, rawRefreshToken) = RefreshTokenSession.CreateNewFamily(
            account.Id,
            refreshLifetime,
            nowUtc);

        dbContext.RefreshTokenSessions.Add(session);
        await dbContext.SaveChangesAsync(cancellationToken);

        var accessToken = jwtTokenService.CreateAccessToken(account, session.FamilyId);

        return new AuthTokenPairResponse(
            account.Id,
            account.Email,
            account.FullName,
            account.Role,
            accessToken.Token,
            accessToken.ExpiresAtUtc,
            rawRefreshToken,
            session.ExpiresAtUtc,
            session.FamilyId);
    }

    public async Task<Result<AuthTokenPairResponse>> RefreshAsync(
        string rawRefreshToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
        {
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.InvalidRefreshToken",
                "Refresh token is invalid."));
        }

        var tokenHash = RefreshTokenSession.HashToken(rawRefreshToken);
        var existing = await dbContext.RefreshTokenSessions
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (existing is null)
        {
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.InvalidRefreshToken",
                "Refresh token is invalid."));
        }

        var nowUtc = timeProvider.GetUtcNow();

        // Reuse or revoked token presented -> revoke entire family immediately
        if (existing.UsedAtUtc is not null || existing.RevokedAtUtc is not null)
        {
            await RevokeFamilyAsync(existing.FamilyId, "Refresh token reuse or revoked token presented.", nowUtc, cancellationToken);
            await auditLogger.RecordAsync(
                "RefreshReuseDetected",
                "Revoked",
                userAccountId: existing.UserAccountId,
                detailCode: "Identity.RefreshTokenRevoked",
                cancellationToken: cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.RefreshTokenRevoked",
                "Refresh token has been revoked."));
        }

        if (existing.ExpiresAtUtc <= nowUtc)
        {
            existing.Revoke("Expired", nowUtc);
            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.RefreshTokenExpired",
                "Refresh token has expired."));
        }

        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.Id == existing.UserAccountId, cancellationToken);

        if (account is null || account.Status != AccountStatus.Active)
        {
            await RevokeFamilyAsync(existing.FamilyId, "Account is not active.", nowUtc, cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.AccountInactive",
                "Account is not eligible for token refresh."));
        }

        var refreshLifetime = TimeSpan.FromDays(jwtOptions.Value.RefreshTokenDays);
        var (replacement, rawReplacement) = RefreshTokenSession.CreateInFamily(
            existing.FamilyId,
            account.Id,
            refreshLifetime,
            nowUtc);

        existing.MarkUsed(replacement.Id, nowUtc);
        dbContext.RefreshTokenSessions.Add(replacement);
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditLogger.RecordAsync(
            "RefreshRotated",
            "Success",
            userAccountId: account.Id,
            email: account.Email,
            cancellationToken: cancellationToken);

        var accessToken = jwtTokenService.CreateAccessToken(account, existing.FamilyId);

        return Result.Success(new AuthTokenPairResponse(
            account.Id,
            account.Email,
            account.FullName,
            account.Role,
            accessToken.Token,
            accessToken.ExpiresAtUtc,
            rawReplacement,
            replacement.ExpiresAtUtc,
            existing.FamilyId));
    }

    public async Task RevokeSessionFamilyAsync(
        Guid familyId,
        Guid userAccountId,
        string reason,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var tokens = await dbContext.RefreshTokenSessions
            .Where(t => t.FamilyId == familyId && t.UserAccountId == userAccountId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in tokens)
        {
            token.Revoke(reason, nowUtc);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await auditLogger.RecordAsync(
            "SessionLoggedOut",
            "Success",
            userAccountId: userAccountId,
            cancellationToken: cancellationToken);
    }

    public async Task RevokeAllUserSessionsAsync(
        Guid userAccountId,
        string reason,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var tokens = await dbContext.RefreshTokenSessions
            .Where(t => t.UserAccountId == userAccountId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in tokens)
        {
            token.Revoke(reason, nowUtc);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await auditLogger.RecordAsync(
            "AllSessionsRevoked",
            "Success",
            userAccountId: userAccountId,
            cancellationToken: cancellationToken);
    }

    public async Task<bool> IsSessionActiveAsync(
        Guid familyId,
        Guid userAccountId,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();

        var isAccountActive = await dbContext.UserAccounts
            .AsNoTracking()
            .AnyAsync(a => a.Id == userAccountId && a.Status == AccountStatus.Active, cancellationToken);

        if (!isAccountActive)
        {
            return false;
        }

        return await dbContext.RefreshTokenSessions
            .AsNoTracking()
            .AnyAsync(
                t => t.FamilyId == familyId &&
                     t.UserAccountId == userAccountId &&
                     t.UsedAtUtc == null &&
                     t.RevokedAtUtc == null &&
                     t.ExpiresAtUtc > nowUtc,
                cancellationToken);
    }

    private async Task RevokeFamilyAsync(
        Guid familyId,
        string reason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var familyTokens = await dbContext.RefreshTokenSessions
            .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in familyTokens)
        {
            token.Revoke(reason, nowUtc);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
