using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsPersistenceIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task OrganizationsDbContext_ShouldMigrateAndEnforceUniqueNormalizedName()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();

        await db.Database.MigrateAsync();

        var now = DateTimeOffset.UtcNow;
        var creatorId = Guid.NewGuid();
        var donor = Organization.Create("Kandy Bakery Co", OrganizationType.Donor, creatorId, "KB-001", now);
        var recipient = Organization.Create("Hope Shelter", OrganizationType.Recipient, creatorId, "HS-002", now);

        db.Organizations.AddRange(donor, recipient);
        await db.SaveChangesAsync();

        var reloadedDonor = await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == donor.Id);
        Assert.Equal(OrganizationType.Donor, reloadedDonor.Type);
        Assert.Equal(OrganizationVerificationStatus.Draft, reloadedDonor.VerificationStatus);
        Assert.Equal("KANDY BAKERY CO", reloadedDonor.NormalizedName);

        var duplicate = Organization.Create("  kandy bakery co  ", OrganizationType.Donor, creatorId, null, now);
        db.Organizations.Add(duplicate);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
