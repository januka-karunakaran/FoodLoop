using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.UnitTests;

public sealed class IdentityAccountTests
{
    [Fact]
    public void UserAccountCreate_ShouldNormalizeEmailAndDefaultToPendingVerification()
    {
        var now = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
        var account = UserAccount.Create(
            "  Donor@FoodLoop.lk ",
            " Colombo Bakery ",
            "hashed-pw-placeholder",
            PlatformRole.Donor,
            now);

        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.Equal("Donor@FoodLoop.lk", account.Email);
        Assert.Equal("DONOR@FOODLOOP.LK", account.NormalizedEmail);
        Assert.Equal("Colombo Bakery", account.FullName);
        Assert.Equal(PlatformRole.Donor, account.Role);
        Assert.Equal(AccountStatus.PendingVerification, account.Status);
        Assert.Null(account.EmailVerifiedAtUtc);
    }

    [Fact]
    public void IdentityDbContextFactory_ShouldHaveInitialIdentityMigrationAndNoPendingChanges()
    {
        var factory = new IdentityDbContextFactory();
        using var context = factory.CreateDbContext([]);

        var migrations = context.Database.GetMigrations().ToArray();

        Assert.NotEmpty(migrations);
        Assert.Contains(migrations, m => m.EndsWith("_InitialIdentity", StringComparison.Ordinal));
        Assert.False(context.Database.HasPendingModelChanges());

        var entity = context.Model.FindEntityType(typeof(UserAccount));
        Assert.NotNull(entity);
        Assert.Equal("user_accounts", entity.GetTableName());
        Assert.Equal(IdentityDbContext.Schema, entity.GetSchema());
    }
}
