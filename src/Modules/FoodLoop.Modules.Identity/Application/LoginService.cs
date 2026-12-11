using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Identity.Application;

public sealed record LoginRequest(string Email, string Password);

public sealed record LoginResult(
    Guid AccountId,
    string Email,
    string FullName,
    PlatformRole Role,
    AccountStatus Status);

public interface ILoginService
{
    Task<Result<LoginResult>> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Authenticates user credentials, enforces lockout, and checks account status policy.
/// </summary>
public sealed class LoginService(
    IdentityDbContext dbContext,
    IAccountPasswordService passwordService,
    IOptions<IdentitySecurityOptions> securityOptions) : ILoginService
{
    public async Task<Result<LoginResult>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = UserAccount.NormalizeEmail(request.Email);
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.NormalizedEmail == normalizedEmail, cancellationToken);

        if (account is null)
        {
            return Result.Failure<LoginResult>(new Error(
                "Identity.InvalidCredentials",
                "Invalid email or password."));
        }

        var passwordResult = passwordService.VerifyAndHandleLockout(account, request.Password);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (passwordResult.IsFailure)
        {
            return Result.Failure<LoginResult>(passwordResult.Error);
        }

        if (account.Status == AccountStatus.Suspended)
        {
            return Result.Failure<LoginResult>(new Error(
                "Identity.AccountSuspended",
                "This account has been suspended."));
        }

        if (account.Status == AccountStatus.PendingVerification &&
            securityOptions.Value.RequireEmailVerificationForLogin)
        {
            return Result.Failure<LoginResult>(new Error(
                "Identity.EmailNotVerified",
                "Email address must be verified before signing in."));
        }

        return Result.Success(new LoginResult(
            account.Id,
            account.Email,
            account.FullName,
            account.Role,
            account.Status));
    }
}
