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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OrganizationsVerificationSubmissionIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task SubmitVerification_ShouldRequireMetadataAndEvidence_TransitionToPendingReview_AndRejectDuplicateSubmit()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-submit-{Guid.NewGuid():N}");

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
                    });
                });

            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
                await scope.ServiceProvider.GetRequiredService<OrganizationsDbContext>().Database.MigrateAsync();
            }

            using var ownerClient = factory.CreateClient();
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"sub-owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

            var createResp = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Submit Org {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "SUB-001"));
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            var org = (await createResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            // 1. Submit without profile metadata -> 400 BadRequest
            var submitIncompleteResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.BadRequest, submitIncompleteResp.StatusCode);

            // 2. Complete profile metadata, submit without evidence -> 400 BadRequest
            var profileResp = await ownerClient.PutAsJsonAsync(
                $"/api/v1/organizations/{org.Id}/profile",
                new UpdateOrganizationProfileRequest(
                    "10 Main St",
                    "Colombo",
                    "Colombo",
                    "00100",
                    "+94 11 555 0100",
                    "verify@submitorg.lk",
                    "Colombo Central",
                    6.9271,
                    79.8612));
            Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);

            var submitNoEvidenceResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.BadRequest, submitNoEvidenceResp.StatusCode);

            // 3. Upload evidence and submit -> 200 OK (PendingReview)
            var validPdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(validPdfBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", "registration.pdf");

            var uploadResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", form);
            Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);

            var submitResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
            var submitted = (await submitResp.Content.ReadFromJsonAsync<OrganizationProfileResponse>())!;
            Assert.Equal(OrganizationVerificationStatus.PendingReview, submitted.VerificationStatus);

            // 4. Re-submitting from PendingReview -> 409 Conflict
            var resubmitResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.Conflict, resubmitResp.StatusCode);

            // 5. Non-member cannot submit -> 403 Forbidden
            using var outsiderClient = factory.CreateClient();
            var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"sub-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

            var outsiderSubmitResp = await outsiderClient.PostAsync($"/api/v1/organizations/{org.Id}/verification/submit", null);
            Assert.Equal(HttpStatusCode.Forbidden, outsiderSubmitResp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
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
            fullName = "Test User",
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
