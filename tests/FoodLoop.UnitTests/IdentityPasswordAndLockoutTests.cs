using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Options;
using FoodLoop.Modules.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FoodLoop.UnitTests;

public sealed class IdentityPasswordAndLockoutTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private static (AccountPasswordService Service, MutableTimeProvider Clock) CreateService()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        var options = Microsoft.Extensions.Options.Options.Create(new IdentitySecurityOptions());
        var hasher = new PasswordHasher<UserAccount>(
            Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions
            {
                CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
                IterationCount = 120_000
            }));
        var validator = new PasswordPolicyValidator(options);

        return (new AccountPasswordService(hasher, validator, options, clock), clock);
    }

    [Fact]
    public void HashPassword_ShouldProduceSaltedNonPlaintextHash()
    {
        var (service, clock) = CreateService();
        var account = UserAccount.Create("donor@foodloop.lk", "Donor", "pending", PlatformRole.Donor, clock.GetUtcNow());

        var hash1 = service.HashPassword(account, "StrongPass!2026");
        var hash2 = service.HashPassword(account, "StrongPass!2026");

        Assert.True(hash1.IsSuccess);
        Assert.True(hash2.IsSuccess);
        Assert.NotEqual("StrongPass!2026", hash1.Value);
        Assert.NotEqual(hash1.Value, hash2.Value);
    }

    [Theory]
    [InlineData("Short!1")]
    [InlineData("nouppercase!123")]
    [InlineData("NOLOWERCASE!123")]
    [InlineData("NoDigitsHere!Abc")]
    [InlineData("NoSymbolHere123Abc")]
    public void HashPassword_ShouldRejectWeakPasswords(string weakPassword)
    {
        var (service, clock) = CreateService();
        var account = UserAccount.Create("donor@foodloop.lk", "Donor", "pending", PlatformRole.Donor, clock.GetUtcNow());

        var result = service.HashPassword(account, weakPassword);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void VerifyAndHandleLockout_ShouldLockAccountAfterMaxFailedAttemptsAndUnlockAfterWindow()
    {
        var (service, clock) = CreateService();
        var account = UserAccount.Create("donor@foodloop.lk", "Donor", "pending", PlatformRole.Donor, clock.GetUtcNow());
        var hashResult = service.HashPassword(account, "StrongPass!2026");
        account.UpdatePasswordHash(hashResult.Value, clock.GetUtcNow());

        for (var i = 0; i < 5; i++)
        {
            var fail = service.VerifyAndHandleLockout(account, "WrongPassword!99");
            Assert.True(fail.IsFailure);
            Assert.Equal("Identity.InvalidCredentials", fail.Error.Code);
        }

        Assert.NotNull(account.LockoutEndUtc);

        // Even the correct password must be rejected while locked out
        var lockedAttempt = service.VerifyAndHandleLockout(account, "StrongPass!2026");
        Assert.True(lockedAttempt.IsFailure);
        Assert.Equal("Identity.AccountLockedOut", lockedAttempt.Error.Code);

        // Advance past 15-minute lockout window
        clock.Advance(TimeSpan.FromMinutes(16));

        var unlockedAttempt = service.VerifyAndHandleLockout(account, "StrongPass!2026");
        Assert.True(unlockedAttempt.IsSuccess);
        Assert.Equal(0, account.AccessFailedCount);
        Assert.Null(account.LockoutEndUtc);
    }
}
