using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Identity.Security;

public interface IAccountPasswordService
{
    Result<string> HashPassword(UserAccount account, string plaintextPassword);

    Result VerifyAndHandleLockout(UserAccount account, string plaintextPassword);
}

/// <summary>
/// Wraps ASP.NET Core Identity PBKDF2 password hashing and account lockout enforcement.
/// </summary>
public sealed class AccountPasswordService(
    IPasswordHasher<UserAccount> passwordHasher,
    IPasswordPolicyValidator policyValidator,
    IOptions<IdentitySecurityOptions> options,
    TimeProvider timeProvider) : IAccountPasswordService
{
    public Result<string> HashPassword(UserAccount account, string plaintextPassword)
    {
        var policyResult = policyValidator.Validate(plaintextPassword);
        if (policyResult.IsFailure)
        {
            return Result.Failure<string>(policyResult.Error);
        }

        var hash = passwordHasher.HashPassword(account, plaintextPassword);
        return Result.Success(hash);
    }

    public Result VerifyAndHandleLockout(UserAccount account, string plaintextPassword)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var security = options.Value;

        if (account.LockoutEndUtc is { } lockoutEnd && lockoutEnd > nowUtc)
        {
            return Result.Failure(new Error(
                "Identity.AccountLockedOut",
                "Account is temporarily locked due to repeated failed sign-in attempts."));
        }

        if (string.IsNullOrEmpty(plaintextPassword))
        {
            account.RecordFailedAccess(
                security.MaxFailedAccessAttempts,
                TimeSpan.FromMinutes(security.LockoutMinutes),
                nowUtc);

            return Result.Failure(new Error(
                "Identity.InvalidCredentials",
                "Invalid email or password."));
        }

        var verification = passwordHasher.VerifyHashedPassword(account, account.PasswordHash, plaintextPassword);
        if (verification == PasswordVerificationResult.Failed)
        {
            account.RecordFailedAccess(
                security.MaxFailedAccessAttempts,
                TimeSpan.FromMinutes(security.LockoutMinutes),
                nowUtc);

            return Result.Failure(new Error(
                "Identity.InvalidCredentials",
                "Invalid email or password."));
        }

        account.ResetAccessFailedCount(nowUtc);

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            account.UpdatePasswordHash(passwordHasher.HashPassword(account, plaintextPassword), nowUtc);
        }

        return Result.Success();
    }
}
