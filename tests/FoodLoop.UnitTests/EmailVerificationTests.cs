using FoodLoop.Modules.Identity.Domain;

namespace FoodLoop.UnitTests;

public sealed class EmailVerificationTests
{
    [Fact]
    public void VerificationToken_ShouldStoreHashAndEnforceSingleUseAndExpiry()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var accountId = Guid.NewGuid();

        var (token, rawToken) = EmailVerificationToken.Create(accountId, TimeSpan.FromHours(24), now);

        Assert.False(string.IsNullOrWhiteSpace(rawToken));
        Assert.NotEqual(rawToken, token.TokenHash);
        Assert.Equal(EmailVerificationToken.HashToken(rawToken), token.TokenHash);

        // First consumption succeeds
        var first = token.TryConsume(now.AddHours(1));
        Assert.True(first.IsSuccess);
        Assert.NotNull(token.ConsumedAtUtc);

        // Replay must fail (single use)
        var replay = token.TryConsume(now.AddHours(2));
        Assert.True(replay.IsFailure);
        Assert.Equal("Identity.VerificationTokenAlreadyUsed", replay.Error.Code);
    }

    [Fact]
    public void VerificationToken_ShouldRejectExpiredToken()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var (token, _) = EmailVerificationToken.Create(Guid.NewGuid(), TimeSpan.FromHours(1), now);

        var expired = token.TryConsume(now.AddHours(1).AddSeconds(1));

        Assert.True(expired.IsFailure);
        Assert.Equal("Identity.VerificationTokenExpired", expired.Error.Code);
        Assert.Null(token.ConsumedAtUtc);
    }
}
