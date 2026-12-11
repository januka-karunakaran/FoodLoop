using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Identity.Application;

public sealed record LoginRequest(string Email, string Password);

public interface ILoginService
{
    Task<Result<AuthTokenPairResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Authenticates user credentials, enforces lockout and account status policy, and issues token sessions.
/// </summary>
public sealed class LoginService(
    IdentityDbContext dbContext,
    IAccountPasswordService passwordService,
    ITokenSessionService tokenSessionService,
    IAuthAuditLogger auditLogger,
    IOptions<IdentitySecurityOptions> securityOptions) : ILoginService
{
    public async Task<Result<AuthTokenPairResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = UserAccount.NormalizeEmail(request.Email);
        var account = await dbContext.UserAccounts
            .SingleOrDefaultAsync(a => a.NormalizedEmail == normalizedEmail, cancellationToken);

        if (account is null)
        {
            await auditLogger.RecordAsync(
                "LoginFailed",
                "Rejected",
                email: request.Email,
                detailCode: "Identity.InvalidCredentials",
                cancellationToken: cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.InvalidCredentials",
                "Invalid email or password."));
        }

        var passwordResult = passwordService.VerifyAndHandleLockout(account, request.Password);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (passwordResult.IsFailure)
        {
            await auditLogger.RecordAsync(
                passwordResult.Error.Code == "Identity.AccountLockedOut" ? "LoginLockedOut" : "LoginFailed",
                "Rejected",
                userAccountId: account.Id,
                email: account.Email,
                detailCode: passwordResult.Error.Code,
                cancellationToken: cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(passwordResult.Error);
        }

        if (account.Status == AccountStatus.Suspended)
        {
            await auditLogger.RecordAsync(
                "LoginBlocked",
                "Rejected",
                userAccountId: account.Id,
                email: account.Email,
                detailCode: "Identity.AccountSuspended",
                cancellationToken: cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.AccountSuspended",
                "This account has been suspended."));
        }

        if (account.Status == AccountStatus.PendingVerification &&
            securityOptions.Value.RequireEmailVerificationForLogin)
        {
            await auditLogger.RecordAsync(
                "LoginBlocked",
                "Rejected",
                userAccountId: account.Id,
                email: account.Email,
                detailCode: "Identity.EmailNotVerified",
                cancellationToken: cancellationToken);
            return Result.Failure<AuthTokenPairResponse>(new Error(
                "Identity.EmailNotVerified",
                "Email address must be verified before signing in."));
        }

        var tokens = await tokenSessionService.IssueSessionAsync(account, cancellationToken);
        await auditLogger.RecordAsync(
            "LoginSucceeded",
            "Success",
            userAccountId: account.Id,
            email: account.Email,
            cancellationToken: cancellationToken);
        return Result.Success(tokens);
    }
}
