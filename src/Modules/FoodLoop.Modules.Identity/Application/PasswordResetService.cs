using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Identity.Application;

public sealed record InitiatePasswordResetRequest(string Email);

public sealed record CompletePasswordResetRequest(string Token, string NewPassword);

public interface IPasswordResetService
{
    Task InitiateResetAsync(string email, CancellationToken cancellationToken);

    Task<Result> CompleteResetAsync(string rawToken, string newPassword, CancellationToken cancellationToken);
}

/// <summary>
/// Handles enumeration-safe password reset initiation and single-use completion with session revocation.
/// </summary>
public sealed class PasswordResetService(
    IdentityDbContext dbContext,
    IAccountPasswordService passwordService,
    ITokenSessionService tokenSessionService,
    IPasswordResetSender resetSender,
    TimeProvider timeProvider) : IPasswordResetService
{
    public static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromHours(1);

    public async Task InitiateResetAsync(string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var normalizedEmail = UserAccount.NormalizeEmail(email);
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.NormalizedEmail == normalizedEmail, cancellationToken);

        if (account is null || account.Status == AccountStatus.Suspended)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow();
        var (tokenEntity, rawToken) = PasswordResetToken.Create(account.Id, DefaultTokenLifetime, nowUtc);
        dbContext.PasswordResetTokens.Add(tokenEntity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await resetSender.SendResetAsync(
            account.Id,
            account.Email,
            rawToken,
            tokenEntity.ExpiresAtUtc,
            cancellationToken);
    }

    public async Task<Result> CompleteResetAsync(
        string rawToken,
        string newPassword,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return Result.Failure(new Error(
                "Identity.InvalidResetToken",
                "Password reset token is invalid."));
        }

        var tokenHash = PasswordResetToken.HashToken(rawToken);
        var token = await dbContext.PasswordResetTokens
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (token is null)
        {
            return Result.Failure(new Error(
                "Identity.InvalidResetToken",
                "Password reset token is invalid."));
        }

        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.Id == token.UserAccountId, cancellationToken);

        if (account is null || account.Status == AccountStatus.Suspended)
        {
            return Result.Failure(new Error(
                "Identity.InvalidResetToken",
                "Password reset token is invalid."));
        }

        var hashResult = passwordService.HashPassword(account, newPassword);
        if (hashResult.IsFailure)
        {
            return Result.Failure(hashResult.Error);
        }

        var nowUtc = timeProvider.GetUtcNow();
        var consumeResult = token.TryConsume(nowUtc);
        if (consumeResult.IsFailure)
        {
            return consumeResult;
        }

        account.UpdatePasswordHash(hashResult.Value, nowUtc);
        account.ResetAccessFailedCount(nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);

        await tokenSessionService.RevokeAllUserSessionsAsync(
            account.Id,
            "Password reset completed.",
            cancellationToken);

        return Result.Success();
    }
}
