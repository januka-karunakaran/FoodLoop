using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class IdentityRegistrationIntegrationTests(PostgresContainerFixture fixture)
{
    [Fact]
    public async Task Register_ShouldCreateAccountAndReturnIdenticalGeneric202ForDuplicateEmail()
    {
        await using var factory = new FoodLoopApiFactory(fixture);
        using var client = factory.CreateClient();

        var suffix = Guid.NewGuid().ToString("N");
        var email = $"bakery.{suffix}@foodloop.lk";

        var firstResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Colombo Bakery",
            password = "StrongPassword!2026",
            role = PlatformRole.Donor
        });

        Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
        var firstBody = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
        var firstMessage = firstBody.GetProperty("message").GetString();

        // Duplicate registration with different casing must return identical generic 202 response
        var duplicateResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = email.ToUpperInvariant(),
            fullName = "Another Name",
            password = "AnotherStrongPassword!2026",
            role = PlatformRole.RecipientOrganization
        });

        Assert.Equal(HttpStatusCode.Accepted, duplicateResponse.StatusCode);
        var duplicateBody = await duplicateResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(firstMessage, duplicateBody.GetProperty("message").GetString());

        await using var dbContext = fixture.CreateIdentityDbContext();
        var normalized = UserAccount.NormalizeEmail(email);
        var accounts = await dbContext.UserAccounts
            .AsNoTracking()
            .Where(a => a.NormalizedEmail == normalized)
            .ToListAsync();

        Assert.Single(accounts);
        Assert.Equal(AccountStatus.PendingVerification, accounts[0].Status);
        Assert.Equal(PlatformRole.Donor, accounts[0].Role);
        Assert.NotEqual("StrongPassword!2026", accounts[0].PasswordHash);
    }
}
