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
public sealed class OrganizationsEvidenceIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task EvidenceEndpoints_ShouldAllowAuthorizedUploadDownload_RejectInvalidFiles_AndBlockUnauthorizedUsers()
    {
        var sender = new CapturingSender();
        var tempStorageRoot = Path.Combine(Path.GetTempPath(), $"foodloop-test-evidence-{Guid.NewGuid():N}");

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
            var ownerToken = await RegisterVerifyAndLoginAsync(ownerClient, sender, $"ev-owner-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.Donor);
            ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

            var createResp = await ownerClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
                $"Evidence Org {Guid.NewGuid():N}",
                OrganizationType.Donor,
                "EV-001"));
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            var org = (await createResp.Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

            // 1. Reject spoofed PDF bytes
            var spoofContent = CreateMultipartFile("spoof.pdf", "application/pdf", "not-actually-a-pdf"u8.ToArray());
            var spoofResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", spoofContent);
            Assert.Equal(HttpStatusCode.BadRequest, spoofResp.StatusCode);

            // 2. Upload valid PDF
            var validPdfBytes = "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"u8.ToArray();
            var uploadContent = CreateMultipartFile("business-license.pdf", "application/pdf", validPdfBytes);
            var uploadResp = await ownerClient.PostAsync($"/api/v1/organizations/{org.Id}/evidence", uploadContent);
            Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
            var uploaded = (await uploadResp.Content.ReadFromJsonAsync<VerificationEvidenceResponse>())!;
            Assert.Equal("business-license.pdf", uploaded.OriginalFileName);
            Assert.Equal(validPdfBytes.Length, uploaded.FileSizeBytes);

            // 3. Owner can list & download with nosniff header
            var listResp = await ownerClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = (await listResp.Content.ReadFromJsonAsync<List<VerificationEvidenceResponse>>())!;
            Assert.Single(list);

            var downloadResp = await ownerClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence/{uploaded.Id}/download");
            Assert.Equal(HttpStatusCode.OK, downloadResp.StatusCode);
            Assert.Equal("nosniff", downloadResp.Headers.GetValues("X-Content-Type-Options").Single());
            var downloadedBytes = await downloadResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(validPdfBytes, downloadedBytes);

            // 4. Non-member cannot list, upload, or download
            using var outsiderClient = factory.CreateClient();
            var outsiderToken = await RegisterVerifyAndLoginAsync(outsiderClient, sender, $"ev-outsider-{Guid.NewGuid():N}@foodloop.lk", PlatformRole.RecipientOrganization);
            outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderToken);

            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence/{uploaded.Id}/download")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.PostAsync(
                $"/api/v1/organizations/{org.Id}/evidence",
                CreateMultipartFile("other.pdf", "application/pdf", validPdfBytes))).StatusCode);

            // 5. Administrator can list and download verification evidence
            using var adminClient = factory.CreateClient();
            var adminEmail = $"ev-admin-{Guid.NewGuid():N}@foodloop.lk";
            var adminToken = await RegisterVerifyAndLoginAsync(adminClient, sender, adminEmail, PlatformRole.Donor);
            using (var scope = factory.Services.CreateScope())
            {
                var identityDb = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                await identityDb.UserAccounts
                    .Where(u => u.Email == adminEmail)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, PlatformRole.Administrator));
            }

            var adminLoginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email = adminEmail,
                password = "StrongPassword#2026!"
            });
            Assert.Equal(HttpStatusCode.OK, adminLoginResp.StatusCode);
            adminToken = (await adminLoginResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

            Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/v1/organizations/{org.Id}/evidence/{uploaded.Id}/download")).StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempStorageRoot))
            {
                Directory.Delete(tempStorageRoot, recursive: true);
            }
        }
    }

    private static MultipartFormDataContent CreateMultipartFile(string fileName, string contentType, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        return form;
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
