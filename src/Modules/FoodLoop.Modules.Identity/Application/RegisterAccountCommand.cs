using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Identity.Security;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Identity.Application;

public sealed record RegisterAccountRequest(
    string Email,
    string FullName,
    string Password,
    PlatformRole Role);

public sealed record RegisterAccountResponse(string Message);

public interface IRegistrationService
{
    Task<Result<RegisterAccountResponse>> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Registers new non-admin user accounts with generic duplicate-email protection.
/// </summary>
public sealed class RegistrationService(
    IdentityDbContext dbContext,
    IAccountPasswordService passwordService,
    IEmailVerificationSender verificationSender,
    IAuthAuditLogger auditLogger,
    TimeProvider timeProvider) : IRegistrationService
{
    private const string GenericAcceptedMessage =
        "If the registration details are valid and eligible, please check your email to verify your account.";

    public async Task<Result<RegisterAccountResponse>> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Role == PlatformRole.Administrator)
        {
            return Result.Failure<RegisterAccountResponse>(new Error(
                "Identity.InvalidSelfRegistrationRole",
                "Administrator accounts cannot be self-registered."));
        }

        var normalizedEmail = UserAccount.NormalizeEmail(request.Email);
        var exists = await dbContext.UserAccounts
            .AsNoTracking()
            .AnyAsync(a => a.NormalizedEmail == normalizedEmail, cancellationToken);

        if (exists)
        {
            await auditLogger.RecordAsync(
                "RegistrationDuplicateSuppressed",
                "Accepted",
                email: request.Email,
                cancellationToken: cancellationToken);
            return Result.Success(new RegisterAccountResponse(GenericAcceptedMessage));
        }

        var nowUtc = timeProvider.GetUtcNow();
        var account = UserAccount.Create(
            request.Email,
            request.FullName,
            "pending_hash",
            request.Role,
            nowUtc);

        var hashResult = passwordService.HashPassword(account, request.Password);
        if (hashResult.IsFailure)
        {
            return Result.Failure<RegisterAccountResponse>(hashResult.Error);
        }

        account.UpdatePasswordHash(hashResult.Value, nowUtc);
        dbContext.UserAccounts.Add(account);

        var (verificationToken, rawToken) = EmailVerificationToken.Create(
            account.Id,
            EmailVerificationService.DefaultTokenLifetime,
            nowUtc);
        dbContext.EmailVerificationTokens.Add(verificationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Concurrent registration race for the same normalized email still returns generic 202
            return Result.Success(new RegisterAccountResponse(GenericAcceptedMessage));
        }

        await verificationSender.SendVerificationAsync(
            account.Id,
            account.Email,
            rawToken,
            verificationToken.ExpiresAtUtc,
            cancellationToken);

        await auditLogger.RecordAsync(
            "RegistrationAccepted",
            "Accepted",
            userAccountId: account.Id,
            email: account.Email,
            cancellationToken: cancellationToken);

        return Result.Success(new RegisterAccountResponse(GenericAcceptedMessage));
    }
}
