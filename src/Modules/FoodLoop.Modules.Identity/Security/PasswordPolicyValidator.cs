using FoodLoop.Modules.Identity.Options;
using FoodLoop.SharedKernel;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Identity.Security;

public interface IPasswordPolicyValidator
{
    Result Validate(string? password);
}

/// <summary>
/// Enforces configured password complexity rules before hashing.
/// </summary>
public sealed class PasswordPolicyValidator(IOptions<IdentitySecurityOptions> options) : IPasswordPolicyValidator
{
    public Result Validate(string? password)
    {
        var policy = options.Value;

        if (string.IsNullOrWhiteSpace(password) || password.Length < policy.MinPasswordLength)
        {
            return Result.Failure(new Error(
                "Identity.PasswordTooShort",
                $"Password must be at least {policy.MinPasswordLength} characters long."));
        }

        if (policy.RequireUppercase && !password.Any(char.IsUpper))
        {
            return Result.Failure(new Error(
                "Identity.PasswordMissingUppercase",
                "Password must contain at least one uppercase character."));
        }

        if (policy.RequireLowercase && !password.Any(char.IsLower))
        {
            return Result.Failure(new Error(
                "Identity.PasswordMissingLowercase",
                "Password must contain at least one lowercase character."));
        }

        if (policy.RequireDigit && !password.Any(char.IsDigit))
        {
            return Result.Failure(new Error(
                "Identity.PasswordMissingDigit",
                "Password must contain at least one numeric digit."));
        }

        if (policy.RequireNonAlphanumeric && password.All(char.IsLetterOrDigit))
        {
            return Result.Failure(new Error(
                "Identity.PasswordMissingSymbol",
                "Password must contain at least one non-alphanumeric symbol."));
        }

        return Result.Success();
    }
}
