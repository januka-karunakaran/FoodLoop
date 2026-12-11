using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Identity.Application;

public sealed record VerifyEmailRequest(string Token);

public sealed record ResendVerificationRequest(string Email);

public interface IEmailVerificationService
{
    Task<Result> VerifyEmailAsync(string rawToken, CancellationToken cancellationToken);

    Task ResendVerificationAsync(string email, CancellationToken cancellationToken);
}

/// <summary>
/// Manages single-use, expiring email verification token issuance and consumption.
/// </summary>
public sealed class EmailVerificationService(
    IdentityDbContext dbContext,
    IEmailVerificationSender verificationSender,
    TimeProvider timeProvider) : IEmailVerificationService
{
    public static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromHours(24);

    public async Task<Result> VerifyEmailAsync(string rawToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return Result.Failure(new Error(
                "Identity.InvalidVerificationToken",
                "Verification token is invalid."));
        }

        var tokenHash = EmailVerificationToken.HashToken(rawToken);
        var token = await dbContext.EmailVerificationTokens
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (token is null)
        {
            return Result.Failure(new Error(
                "Identity.InvalidVerificationToken",
                "Verification token is invalid."));
        }

        var nowUtc = timeProvider.GetUtcNow();
        var consumeResult = token.TryConsume(nowUtc);
        if (consumeResult.IsFailure)
        {
            return consumeResult;
        }

        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.Id == token.UserAccountId, cancellationToken);

        if (account is null)
        {
            return Result.Failure(new Error(
                "Identity.AccountNotFound",
                "Account associated with this token was not found."));
        }

        account.MarkEmailVerified(nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task ResendVerificationAsync(string email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var normalizedEmail = UserAccount.NormalizeEmail(email);
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.NormalizedEmail == normalizedEmail, cancellationToken);

        if (account is null || account.Status != AccountStatus.PendingVerification)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow();
        var (tokenEntity, rawToken) = EmailVerificationToken.Create(account.Id, DefaultTokenLifetime, nowUtc);
        dbContext.EmailVerificationTokens.Add(tokenEntity);
        await dbContext.SaveChangesAsync(cancellationToken);

        await verificationSender.SendVerificationAsync(
            account.Id,
            account.Email,
            rawToken,
            tokenEntity.ExpiresAtUtc,
            cancellationToken);
    }
}
