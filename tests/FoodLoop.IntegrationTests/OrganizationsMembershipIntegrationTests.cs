using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsMembershipIntegrationTests(PostgresContainerFixture fixture)
{
    private sealed class CapturingSender : IEmailVerificationSender
    {
        public ConcurrentDictionary<string, string> Tokens { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task SendVerificationAsync(
            Guid userAccountId,
            string email,
            string rawToken,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken)
        {
            Tokens[email] = rawToken;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task CreateOrganization_ShouldCreateOwnerMembership_RejectDuplicates_AndRollbackOnFailure()
    {
        var sender = new CapturingSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmailVerificationSender>();
                    services.AddSingleton<IEmailVerificationSender>(sender);
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await identityDb.Database.MigrateAsync();

            var orgDb = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();
            await orgDb.Database.MigrateAsync();
        }

        using var client = factory.CreateClient();
        var email = $"org-owner-{Guid.NewGuid():N}@foodloop.lk";

        var registerResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Org Owner",
            password = "StrongPassword#2026!",
            role = PlatformRole.Donor
        });
        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);

        var verifyResponse = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = sender.Tokens[email]
        });
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = "StrongPassword#2026!"
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var loginJson = await loginResponse.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = loginJson.GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        // 1. Create organization + owner membership atomically
        var createResponse = await client.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            "Galle Food Rescue",
            OrganizationType.Donor,
            "GFR-101"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<OrganizationSummaryResponse>();
        Assert.NotNull(created);
        Assert.Equal("Galle Food Rescue", created.Name);
        Assert.Equal(OrganizationType.Donor, created.Type);
        Assert.Equal(OrganizationVerificationStatus.Draft, created.VerificationStatus);
        Assert.Equal(OrganizationRole.Owner, created.MyRole);

        // 2. Verify /mine lists the organization
        var mineResponse = await client.GetAsync("/api/v1/organizations/mine");
        Assert.Equal(HttpStatusCode.OK, mineResponse.StatusCode);
        var mine = await mineResponse.Content.ReadFromJsonAsync<List<OrganizationSummaryResponse>>();
        Assert.NotNull(mine);
        Assert.Contains(mine, o => o.Id == created.Id && o.MyRole == OrganizationRole.Owner);

        // 3. Duplicate organization name returns 409 Conflict
        var duplicateResponse = await client.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            "  galle food rescue  ",
            OrganizationType.Donor,
            null));
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        // 4. Duplicate membership constraint & transaction rollback verification
        using (var scope = factory.Services.CreateScope())
        {
            var orgDb = scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>();
            var existingMembership = await orgDb.Memberships.AsNoTracking().SingleAsync(m => m.OrganizationId == created.Id);

            var duplicateMembership = OrganizationMembership.CreateMember(
                created.Id,
                existingMembership.AccountId,
                OrganizationRole.Staff,
                existingMembership.AccountId,
                DateTimeOffset.UtcNow);
            orgDb.Memberships.Add(duplicateMembership);
            await Assert.ThrowsAsync<DbUpdateException>(() => orgDb.SaveChangesAsync());
            orgDb.ChangeTracker.Clear();

            // Verify explicit transaction rollback leaves zero orphaned organization rows
            var rollbackOrgName = $"Rollback Org {Guid.NewGuid():N}";
            var rollbackOrg = Organization.Create(
                rollbackOrgName,
                OrganizationType.Recipient,
                existingMembership.AccountId,
                null,
                DateTimeOffset.UtcNow);

            await using var tx = await orgDb.Database.BeginTransactionAsync();
            orgDb.Organizations.Add(rollbackOrg);
            await orgDb.SaveChangesAsync();

            // Force a constraint failure on memberships inside the same transaction
            var invalidSecondMembership = OrganizationMembership.CreateMember(
                created.Id,
                existingMembership.AccountId,
                OrganizationRole.Collector,
                existingMembership.AccountId,
                DateTimeOffset.UtcNow);
            orgDb.Memberships.Add(invalidSecondMembership);
            await Assert.ThrowsAsync<DbUpdateException>(() => orgDb.SaveChangesAsync());
            await tx.RollbackAsync();

            orgDb.ChangeTracker.Clear();
            var persistedRollbackOrg = await orgDb.Organizations
                .AsNoTracking()
                .AnyAsync(o => o.Id == rollbackOrg.Id);
            Assert.False(persistedRollbackOrg);
        }
    }
}
