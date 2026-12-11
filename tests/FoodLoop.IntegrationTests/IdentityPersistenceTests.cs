using FoodLoop.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentityPersistenceTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task UserAccounts_ShouldEnforceCaseInsensitiveEmailUniquenessInPostgres()
    {
        var now = DateTimeOffset.UtcNow;
        var uniqueSuffix = Guid.NewGuid().ToString("N");
        var firstEmail = $"donor.{uniqueSuffix}@foodloop.lk";
        var duplicateEmail = $"DONOR.{uniqueSuffix.ToUpperInvariant()}@FOODLOOP.LK";

        await using (var writeContext = fixture.CreateIdentityDbContext())
        {
            writeContext.UserAccounts.Add(UserAccount.Create(
                firstEmail,
                "First Donor",
                "synthetic_hash_1",
                PlatformRole.Donor,
                now));
            await writeContext.SaveChangesAsync();
        }

        await using var duplicateContext = fixture.CreateIdentityDbContext();
        duplicateContext.UserAccounts.Add(UserAccount.Create(
            duplicateEmail,
            "Duplicate Donor",
            "synthetic_hash_2",
            PlatformRole.Donor,
            now));

        await Assert.ThrowsAsync<DbUpdateException>(() => duplicateContext.SaveChangesAsync());
    }
}
