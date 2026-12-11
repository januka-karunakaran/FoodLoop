using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Security;
using Microsoft.IdentityModel.Tokens;

namespace FoodLoop.UnitTests;

public sealed class JwtAndRefreshRotationTests
{
    private sealed class FixedTimeProvider(DateTimeOffset nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => nowUtc;
    }

    [Fact]
    public void JwtTokenService_ShouldIssueValidSignedTokenWithRoleAndSessionFamily()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var jwtOptions = new JwtTokenOptions
        {
            Issuer = "foodloop-test",
            Audience = "foodloop-clients",
            SigningKey = "synthetic-test-signing-key-at-least-32-chars",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 14
        };

        var service = new JwtTokenService(
            Microsoft.Extensions.Options.Options.Create(jwtOptions),
            new FixedTimeProvider(now));

        var account = UserAccount.Create("donor@foodloop.lk", "Colombo Donor", "hash", PlatformRole.Donor, now);
        var familyId = Guid.NewGuid();

        var issued = service.CreateAccessToken(account, familyId);

        Assert.Equal(now.AddMinutes(15), issued.ExpiresAtUtc);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(
            issued.Token,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwtOptions.Issuer,
                ValidateAudience = true,
                ValidAudience = jwtOptions.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
                ValidateLifetime = true,
                LifetimeValidator = (_, expires, _, _) => expires > now.UtcDateTime,
                NameClaimType = "name",
                RoleClaimType = "role"
            },
            out _);

        Assert.Equal(account.Id.ToString(), principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value);
        Assert.Equal(familyId.ToString(), principal.FindFirst(JwtTokenService.SessionIdClaimType)?.Value);
        Assert.Equal("Donor", principal.FindFirst("role")?.Value);
        Assert.True(principal.IsInRole("Donor"));
    }

    [Fact]
    public void RefreshTokenSession_ShouldTrackUsageAndRevocation()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var (session, raw) = RefreshTokenSession.CreateNewFamily(Guid.NewGuid(), TimeSpan.FromDays(14), now);

        Assert.NotEqual(raw, session.TokenHash);
        Assert.True(session.IsActive(now.AddDays(1)));
        Assert.False(session.IsActive(now.AddDays(15)));

        session.MarkUsed(Guid.NewGuid(), now.AddMinutes(5));
        Assert.False(session.IsActive(now.AddMinutes(6)));

        session.Revoke("Reuse detected", now.AddMinutes(6));
        Assert.NotNull(session.RevokedAtUtc);
    }
}
