using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Modules.Claims.Application;
using FoodLoop.Modules.Claims.Domain;
using FoodLoop.Modules.Claims.Persistence;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.Modules.Safety.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ClaimsAtomicTransactionRollbackTests(PostgresContainerFixture fixture)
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

    private sealed class FaultyClaimRepository(ClaimsDbContext db) : IClaimReservationRepository
    {
        private readonly ClaimReservationRepository _inner = new(db);
        public bool FailNextSave { get; set; }

        public Task<Claim?> FindByIdempotencyKeyAsync(Guid recipientOrganizationId, string idempotencyKey, CancellationToken cancellationToken)
            => _inner.FindByIdempotencyKeyAsync(recipientOrganizationId, idempotencyKey, cancellationToken);

        public Task<Result> SaveNewClaimAtomicAsync(
            Claim claim,
            InventoryReservation reservation,
            ClaimAuditRecord auditRecord,
            ClaimOutboxEvent outboxEvent,
            Func<Task<Result>>? postInsertCheck,
            CancellationToken cancellationToken)
        {
            if (FailNextSave)
            {
                return _inner.SaveNewClaimAtomicAsync(
                    claim,
                    reservation,
                    auditRecord,
                    outboxEvent,
                    () => Task.FromResult(Result.Failure(new Error("claims.outbox_failure", "Simulated outbox failure."))),
                    cancellationToken);
            }

            return _inner.SaveNewClaimAtomicAsync(claim, reservation, auditRecord, outboxEvent, postInsertCheck, cancellationToken);
        }
    }

    [Fact]
    public async Task AtomicClaimCreation_PersistsClaimAuditAndOutboxTogether_AndCompensatesOfferOnRollback()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-claims-tx-{Guid.NewGuid():N}");
        var failNext = false;

        try
        {
            await using var factory = new FoodLoopApiFactory(fixture)
                .WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development");
                    builder.ConfigureAppConfiguration((_, config) =>
                    {
                        config.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["OrganizationsStorage:RootPath"] = tempStorageRoot
                        });
                    });
                    builder.ConfigureServices(services =>
                    {
                        services.RemoveAll<IEmailVerificationSender>();
                        services.AddSingleton<IEmailVerificationSender>(sender);
                        services.RemoveAll<IClaimReservationRepository>();
                        services.AddScoped<IClaimReservationRepository>(sp =>
                            new FaultyClaimRepository(sp.GetRequiredService<ClaimsDbContext>())
                            {
                                FailNextSave = failNext
                            });
                    });
                });

            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OffersDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<SafetyDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<ClaimsDbContext>().Database.MigrateAsync();
            }

            using var adminClient = factory.CreateClient();
            var adminEmail = $"ctx-admin-{Guid.NewGuid():N}@foodloop.lk";
            await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await identityDb.UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }
            var adminLogin = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = "StrongPassword#2026!" });
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                (await adminLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!);

            using var recClient = factory.CreateClient();
            var token = await RegisterVerifyAndLoginAsync(recClient, sender, $"ctx-rec-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            recClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var recOrg = await CreateAndVerifyOrgAsync(recClient, adminClient, $"CTX Rec {Guid.NewGuid():N}", OrganizationType.Recipient);

            var now = DateTimeOffset.UtcNow;
            var offer = FoodOffer.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "Atomic Outbox Bread", "Fresh", FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf, 10m, now);
            offer.SetPickupWindowAndLocation(now.AddMinutes(10), now.AddHours(3), now.AddHours(4), "10 St", "Colombo", "Colombo", 6.9271, 79.8612, now);
            offer.SetSafetyDetails(StorageCondition.Ambient, "Contains wheat", "Keep dry", null, now.AddHours(6), true, now);
            offer.Publish(now);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                db.FoodOffers.Add(offer);
                await db.SaveChangesAsync();
            }

            try
            {
                // 1. Simulate failure inside ClaimsDbContext transaction -> must rollback Claims AND compensate Offer ReservedQuantity back to 0
                failNext = true;
                var failedResp = await recClient.PostAsJsonAsync("/api/v1/claims", new CreateClaimRequest(offer.Id, recOrg.Id, 4m, "Loaf"));
                Assert.Equal(HttpStatusCode.BadRequest, failedResp.StatusCode);

                using (var scope = factory.Services.CreateScope())
                {
                    var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                    var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                    Assert.False(await claimsDb.Claims.AnyAsync(c => c.OfferId == offer.Id));
                    Assert.False(await claimsDb.InventoryReservations.AnyAsync(r => r.OfferId == offer.Id));
                    Assert.False(await claimsDb.ClaimAuditRecords.AnyAsync(a => a.OfferId == offer.Id));
                    Assert.False(await claimsDb.ClaimOutboxEvents.AnyAsync(e => e.OfferId == offer.Id));

                    var persistedOffer = await offersDb.FoodOffers.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
                    Assert.Equal(0m, persistedOffer.ReservedQuantity);
                    Assert.Equal(FoodOfferStatus.Published, persistedOffer.Status);
                }

                // 2. Normal execution -> persists Claim, InventoryReservation, ClaimAuditRecord, AND ClaimOutboxEvent together
                failNext = false;
                var okResp = await recClient.PostAsJsonAsync("/api/v1/claims", new CreateClaimRequest(offer.Id, recOrg.Id, 4m, "Loaf"));
                Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);
                var claim = (await okResp.Content.ReadFromJsonAsync<ClaimResponse>())!;

                using (var scope = factory.Services.CreateScope())
                {
                    var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                    Assert.True(await claimsDb.Claims.AnyAsync(c => c.Id == claim.Id));
                    Assert.True(await claimsDb.InventoryReservations.AnyAsync(r => r.ClaimId == claim.Id));
                    Assert.True(await claimsDb.ClaimAuditRecords.AnyAsync(a => a.ClaimId == claim.Id));
                    Assert.True(await claimsDb.ClaimOutboxEvents.AnyAsync(e => e.ClaimId == claim.Id && e.EventType == "ClaimReserved"));
                }
            }
            finally
            {
                using var scope = factory.Services.CreateScope();
                var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
                var offersDb = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
                await claimsDb.Claims.Where(c => c.OfferId == offer.Id).ExecuteDeleteAsync();
                await offersDb.FoodOffers.Where(o => o.Id == offer.Id).ExecuteDeleteAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
    }

    private static async Task<OrganizationSummaryResponse> CreateAndVerifyOrgAsync(
        HttpClient memberClient,
        HttpClient adminClient,
        string name,
        OrganizationType type)
    {
        var org = (await (await memberClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            name,
            type,
            $"REG-{Guid.NewGuid():N}"[..12]))).Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        Assert.Equal(HttpStatusCode.OK, (await memberClient.PutAsJsonAsync(
            $"/api/v1/organizations/{org.Id}/profile",
            new UpdateOrganizationProfileRequest("10 Private St", "Colombo", "Colombo", "00100", "+94 11 111 2222", "org@foodloop.lk", "Colombo", 6.9271, 79.8612))).StatusCode);

        var pdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(pdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "cert.pdf");
        Assert.Equal(HttpStatusCode.Created, (await memberClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await memberClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/v1/admin/organizations/{org.Id}/approve", new VerificationDecisionRequest("OK"))).StatusCode);

        return org;
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            fullName = "Tx Tester",
            password = "StrongPassword#2026!",
            role
        });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new
        {
            token = sender.Tokens[email]
        });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = "StrongPassword#2026!"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var json = await login.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("accessToken").GetString()!;
    }
}
