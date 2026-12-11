using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace FoodLoop.Modules.Identity.Security;

public sealed record AccessTokenResult(string Token, DateTimeOffset ExpiresAtUtc);

public interface IJwtTokenService
{
    AccessTokenResult CreateAccessToken(UserAccount account, Guid sessionFamilyId);
}

/// <summary>
/// Issues signed JWT access tokens with role and session family claims.
/// </summary>
public sealed class JwtTokenService(
    IOptions<JwtTokenOptions> options,
    TimeProvider timeProvider) : IJwtTokenService
{
    public const string SessionIdClaimType = "sid";

    public AccessTokenResult CreateAccessToken(UserAccount account, Guid sessionFamilyId)
    {
        var jwt = options.Value;
        var nowUtc = timeProvider.GetUtcNow();
        var expiresAtUtc = nowUtc.AddMinutes(jwt.AccessTokenMinutes);

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        Claim[] claims =
        [
            new(JwtRegisteredClaimNames.Sub, account.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, account.Email),
            new(JwtRegisteredClaimNames.Name, account.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(SessionIdClaimType, sessionFamilyId.ToString()),
            new("role", account.Role.ToString())
        ];

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = nowUtc.UtcDateTime,
            IssuedAt = nowUtc.UtcDateTime,
            Expires = expiresAtUtc.UtcDateTime,
            SigningCredentials = credentials
        };

        var handler = new JwtSecurityTokenHandler();
        var token = handler.CreateToken(descriptor);
        return new AccessTokenResult(handler.WriteToken(token), expiresAtUtc);
    }
}
