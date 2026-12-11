using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using FoodLoop.Api.Conventions;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Security;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Identity module endpoints onto the versioned API route group.
/// </summary>
public static class IdentityEndpoints
{
    public static RouteGroupBuilder MapIdentityEndpoints(this RouteGroupBuilder v1)
    {
        var auth = v1.MapGroup("/auth");
        const string authRateLimit = "auth-strict";

        auth.MapPost("/register", async (
                RegisterAccountRequest request,
                IRegistrationService registrationService,
                CancellationToken cancellationToken) =>
            {
                var result = await registrationService.RegisterAsync(request, cancellationToken);
                if (result.IsFailure)
                {
                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Accepted(value: result.Value);
            })
            .AddEndpointFilter<ValidationFilter<RegisterAccountRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/verify-email", async (
                VerifyEmailRequest request,
                IEmailVerificationService verificationService,
                CancellationToken cancellationToken) =>
            {
                var result = await verificationService.VerifyEmailAsync(request.Token, cancellationToken);
                if (result.IsFailure)
                {
                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Ok(new { verified = true });
            })
            .AddEndpointFilter<ValidationFilter<VerifyEmailRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/resend-verification", async (
                ResendVerificationRequest request,
                IEmailVerificationService verificationService,
                CancellationToken cancellationToken) =>
            {
                await verificationService.ResendVerificationAsync(request.Email, cancellationToken);
                return Results.Accepted(value: new
                {
                    message = "If the account exists and requires verification, a new verification email has been sent."
                });
            })
            .AddEndpointFilter<ValidationFilter<ResendVerificationRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/login", async (
                LoginRequest request,
                ILoginService loginService,
                CancellationToken cancellationToken) =>
            {
                var result = await loginService.LoginAsync(request, cancellationToken);
                if (result.IsFailure)
                {
                    var statusCode = result.Error.Code switch
                    {
                        "Identity.AccountLockedOut" => StatusCodes.Status423Locked,
                        "Identity.AccountSuspended" or "Identity.EmailNotVerified" => StatusCodes.Status403Forbidden,
                        _ => StatusCodes.Status401Unauthorized
                    };

                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: statusCode,
                        type: $"https://httpstatuses.io/{statusCode}",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<LoginRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/refresh", async (
                RefreshTokenRequest request,
                ITokenSessionService tokenSessionService,
                CancellationToken cancellationToken) =>
            {
                var result = await tokenSessionService.RefreshAsync(request.RefreshToken, cancellationToken);
                if (result.IsFailure)
                {
                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: StatusCodes.Status401Unauthorized,
                        type: "https://httpstatuses.io/401",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Ok(result.Value);
            })
            .AddEndpointFilter<ValidationFilter<RefreshTokenRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/password-reset/initiate", async (
                InitiatePasswordResetRequest request,
                IPasswordResetService passwordResetService,
                CancellationToken cancellationToken) =>
            {
                await passwordResetService.InitiateResetAsync(request.Email, cancellationToken);
                return Results.Accepted(value: new
                {
                    message = "If an eligible account exists for that email, a password reset link has been sent."
                });
            })
            .AddEndpointFilter<ValidationFilter<InitiatePasswordResetRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/password-reset/complete", async (
                CompletePasswordResetRequest request,
                IPasswordResetService passwordResetService,
                CancellationToken cancellationToken) =>
            {
                var result = await passwordResetService.CompleteResetAsync(
                    request.Token,
                    request.NewPassword,
                    cancellationToken);

                if (result.IsFailure)
                {
                    return Results.Problem(
                        title: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest,
                        type: "https://httpstatuses.io/400",
                        extensions: new Dictionary<string, object?>
                        {
                            ["code"] = result.Error.Code
                        });
                }

                return Results.Ok(new { reset = true });
            })
            .AddEndpointFilter<ValidationFilter<CompletePasswordResetRequest>>()
            .RequireRateLimiting(authRateLimit)
            .AllowAnonymous();

        auth.MapPost("/logout", async (
                ClaimsPrincipal user,
                ITokenSessionService tokenSessionService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetSessionClaims(user, out var accountId, out var familyId))
                {
                    return Results.Unauthorized();
                }

                await tokenSessionService.RevokeSessionFamilyAsync(
                    familyId,
                    accountId,
                    "User logged out.",
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization();

        auth.MapPost("/revoke-all-sessions", async (
                ClaimsPrincipal user,
                ITokenSessionService tokenSessionService,
                CancellationToken cancellationToken) =>
            {
                if (!TryGetSessionClaims(user, out var accountId, out _))
                {
                    return Results.Unauthorized();
                }

                await tokenSessionService.RevokeAllUserSessionsAsync(
                    accountId,
                    "User revoked all active sessions.",
                    cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization();

        auth.MapGet("/me", (ClaimsPrincipal user) =>
            {
                if (!TryGetSessionClaims(user, out var accountId, out var familyId))
                {
                    return Results.Unauthorized();
                }

                return Results.Ok(new
                {
                    accountId,
                    email = user.FindFirst(JwtRegisteredClaimNames.Email)?.Value,
                    fullName = user.FindFirst("name")?.Value,
                    role = user.FindFirst("role")?.Value,
                    sessionFamilyId = familyId
                });
            })
            .RequireAuthorization();

        var roles = auth.MapGroup("/roles");

        roles.MapGet("/donor", () => Results.Ok(new { role = nameof(PlatformRole.Donor) }))
            .RequireAuthorization(AuthorizationPolicies.RequireDonor);

        roles.MapGet("/recipient", () => Results.Ok(new { role = nameof(PlatformRole.RecipientOrganization) }))
            .RequireAuthorization(AuthorizationPolicies.RequireRecipientOrganization);

        roles.MapGet("/collector", () => Results.Ok(new { role = nameof(PlatformRole.Collector) }))
            .RequireAuthorization(AuthorizationPolicies.RequireCollector);

        roles.MapGet("/admin", () => Results.Ok(new { role = nameof(PlatformRole.Administrator) }))
            .RequireAuthorization(AuthorizationPolicies.RequireAdministrator);

        return v1;
    }

    private static bool TryGetSessionClaims(ClaimsPrincipal user, out Guid accountId, out Guid familyId)
    {
        accountId = Guid.Empty;
        familyId = Guid.Empty;

        var sub = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var sid = user.FindFirst(JwtTokenService.SessionIdClaimType)?.Value;

        return Guid.TryParse(sub, out accountId) && Guid.TryParse(sid, out familyId);
    }
}

/// <summary>
/// Validates <see cref="RegisterAccountRequest"/> payloads.
/// </summary>
public sealed class RegisterAccountRequestValidator : AbstractValidator<RegisterAccountRequest>
{
    public RegisterAccountRequestValidator(IPasswordPolicyValidator passwordPolicyValidator)
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .MaximumLength(320)
            .EmailAddress();

        RuleFor(x => x.FullName)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(200);

        RuleFor(x => x.Role)
            .IsInEnum()
            .Must(role => role != PlatformRole.Administrator)
            .WithMessage("Administrator accounts cannot be self-registered.");

        RuleFor(x => x.Password)
            .NotEmpty()
            .Custom((password, context) =>
            {
                var result = passwordPolicyValidator.Validate(password);
                if (result.IsFailure)
                {
                    context.AddFailure(result.Error.Message);
                }
            });
    }
}

/// <summary>
/// Validates <see cref="VerifyEmailRequest"/> payloads.
/// </summary>
public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(512);
    }
}

/// <summary>
/// Validates <see cref="ResendVerificationRequest"/> payloads.
/// </summary>
public sealed class ResendVerificationRequestValidator : AbstractValidator<ResendVerificationRequest>
{
    public ResendVerificationRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(320).EmailAddress();
    }
}

/// <summary>
/// Validates <see cref="LoginRequest"/> payloads.
/// </summary>
public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(320).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(256);
    }
}

/// <summary>
/// Validates <see cref="RefreshTokenRequest"/> payloads.
/// </summary>
public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(512);
    }
}

/// <summary>
/// Validates <see cref="InitiatePasswordResetRequest"/> payloads.
/// </summary>
public sealed class InitiatePasswordResetRequestValidator : AbstractValidator<InitiatePasswordResetRequest>
{
    public InitiatePasswordResetRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(320).EmailAddress();
    }
}

/// <summary>
/// Validates <see cref="CompletePasswordResetRequest"/> payloads.
/// </summary>
public sealed class CompletePasswordResetRequestValidator : AbstractValidator<CompletePasswordResetRequest>
{
    public CompletePasswordResetRequestValidator(IPasswordPolicyValidator passwordPolicyValidator)
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(512);
        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .Custom((password, context) =>
            {
                var result = passwordPolicyValidator.Validate(password);
                if (result.IsFailure)
                {
                    context.AddFailure(result.Error.Message);
                }
            });
    }
}
