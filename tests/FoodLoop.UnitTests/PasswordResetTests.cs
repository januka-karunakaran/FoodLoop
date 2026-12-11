using FoodLoop.Modules.Identity.Domain;

namespace FoodLoop.UnitTests;

public sealed class PasswordResetTests
{
    [Fact]
    public void PasswordResetToken_ShouldStoreHashAndEnforceSingleUseAndExpiry()
    {
        var now = new DateTimeOffset(2026, 12, 11, 11, 0, 0, TimeSpan.Zero);
        var (token, raw) = PasswordResetToken.Create(Guid.NewGuid(), TimeSpan.FromHours(1), now);

        Assert.NotEqual(raw, token.TokenHash);
        Assert.Equal(PasswordResetToken.HashToken(raw), token.TokenHash);

        var first = token.TryConsume(now.AddMinutes(10));
        Assert.True(first.IsSuccess);

        var replay = token.TryConsume(now.AddMinutes(15));
        Assert.True(replay.IsFailure);
        Assert.Equal("Identity.ResetTokenAlreadyUsed", replay.Error.Code);
    }

    [Fact]
    public void PasswordResetToken_ShouldRejectExpiredToken()
    {
        var now = new DateTimeOffset(2026, 12, 11, 11, 0, 0, TimeSpan.Zero);
        var (token, _) = PasswordResetToken.Create(Guid.NewGuid(), TimeSpan.FromHours(1), now);

        var expired = token.TryConsume(now.AddHours(1).AddSeconds(1));
        Assert.True(expired.IsFailure);
        Assert.Equal("Identity.ResetTokenExpired", expired.Error.Code);
    }
}
