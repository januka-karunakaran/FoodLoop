using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FoodLoop.Api.Hubs;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Persistence;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel.Contracts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoodLoop.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class NotificationsSignalRIntegrationTests(PostgresContainerFixture fixture)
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
    public async Task NotificationHub_EnforcesJwtAuth_ScopedGroupSubscriptions_AndReconnectDelivery()
    {
        var sender = new CapturingSender();

        await using var factory = new FoodLoopApiFactory(fixture)
            .WithWebHostBuilder(builder =>
            {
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

        using var clientA = factory.CreateClient();
        var emailA = $"sig-a-{Guid.NewGuid():N}@foodloop.lk";
        var tokenA = await RegisterVerifyAndLoginAsync(clientA, sender, emailA, PlatformRole.Donor);
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = factory.CreateClient();
        var emailB = $"sig-b-{Guid.NewGuid():N}@foodloop.lk";
        var tokenB = await RegisterVerifyAndLoginAsync(clientB, sender, emailB, PlatformRole.RecipientOrganization);
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        var orgA = (await (await clientA.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Sig Org A {Guid.NewGuid():N}"[..20], OrganizationType.Donor, $"SIG-{Guid.NewGuid():N}"[..10])))
            .Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        var orgB = (await (await clientB.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest(
            $"Sig Org B {Guid.NewGuid():N}"[..20], OrganizationType.Recipient, $"SIG-{Guid.NewGuid():N}"[..10])))
            .Content.ReadFromJsonAsync<OrganizationSummaryResponse>())!;

        Guid userAId;
        using (var scope = factory.Services.CreateScope())
        {
            userAId = (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().UserAccounts.SingleAsync(u => u.Email == emailA)).Id;
        }

        var hubUri = new Uri(factory.Server.BaseAddress, NotificationHub.HubPath);

        // 1. Unauthenticated connection rejected
        await using var unauthConn = new HubConnectionBuilder()
            .WithUrl(hubUri, o => o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler())
            .Build();
        await Assert.ThrowsAsync<HttpRequestException>(() => unauthConn.StartAsync());

        // 2. Authenticated connection succeeds, receives user-scoped push
        var received = new ConcurrentQueue<NotificationRealtimeMessage>();
        var tcsUser = new TaskCompletionSource<NotificationRealtimeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var connA = new HubConnectionBuilder()
            .WithUrl(hubUri, o =>
            {
                o.AccessTokenProvider = () => Task.FromResult<string?>(tokenA);
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        connA.On<NotificationRealtimeMessage>(NotificationHub.ReceiveMethod, msg =>
        {
            received.Enqueue(msg);
            tcsUser.TrySetResult(msg);
        });

        await connA.StartAsync();
        Assert.Equal(HubConnectionState.Connected, connA.State);

        using (var scope = factory.Services.CreateScope())
        {
            var pusher = scope.ServiceProvider.GetRequiredService<INotificationRealtimePusher>();
            await pusher.PushToUserAsync(userAId, new NotificationRealtimeMessage(
                Guid.NewGuid(), NotificationEventType.ClaimSubmitted, "New Claim", "User push", "Claim", Guid.NewGuid(), DateTimeOffset.UtcNow));
        }

        var userMsg = await tcsUser.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("New Claim", userMsg.Title);

        // 3. Subscribing to another org's group -> HubException (notifications.forbidden)
        var forbiddenEx = await Assert.ThrowsAsync<HubException>(() => connA.InvokeAsync("SubscribeOrganization", orgB.Id));
        Assert.Contains("notifications.forbidden", forbiddenEx.Message);

        // 4. Subscribing to own org succeeds and receives org-scoped push
        await connA.InvokeAsync("SubscribeOrganization", orgA.Id);
        var tcsOrg = new TaskCompletionSource<NotificationRealtimeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        connA.On<NotificationRealtimeMessage>(NotificationHub.ReceiveMethod, msg =>
        {
            if (msg.Title == "Org Push") tcsOrg.TrySetResult(msg);
        });

        using (var scope = factory.Services.CreateScope())
        {
            var pusher = scope.ServiceProvider.GetRequiredService<INotificationRealtimePusher>();
            await pusher.PushToOrganizationAsync(orgA.Id, new NotificationRealtimeMessage(
                Guid.NewGuid(), NotificationEventType.PickupScheduled, "Org Push", "Org scoped", "Pickup", Guid.NewGuid(), DateTimeOffset.UtcNow));
        }

        var orgMsg = await tcsOrg.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Org Push", orgMsg.Title);

        // 5. Disconnect and reconnect cleanly -> receives subsequent push
        await connA.StopAsync();
        Assert.Equal(HubConnectionState.Disconnected, connA.State);

        var tcsReconnect = new TaskCompletionSource<NotificationRealtimeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        connA.On<NotificationRealtimeMessage>(NotificationHub.ReceiveMethod, msg =>
        {
            if (msg.Title == "After Reconnect") tcsReconnect.TrySetResult(msg);
        });

        await connA.StartAsync();
        Assert.Equal(HubConnectionState.Connected, connA.State);

        using (var scope = factory.Services.CreateScope())
        {
            var pusher = scope.ServiceProvider.GetRequiredService<INotificationRealtimePusher>();
            await pusher.PushToUserAsync(userAId, new NotificationRealtimeMessage(
                Guid.NewGuid(), NotificationEventType.HandoverCompleted, "After Reconnect", "Reconnected", "Pickup", Guid.NewGuid(), DateTimeOffset.UtcNow));
        }

        var reconnMsg = await tcsReconnect.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("After Reconnect", reconnMsg.Title);
    }

    private static async Task<string> RegisterVerifyAndLoginAsync(
        HttpClient client,
        CapturingSender sender,
        string email,
        PlatformRole role)
    {
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = "StrongPassword#2026!", fullName = "SignalR User", role });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);

        Assert.True(sender.Tokens.TryGetValue(email, out var token));
        var verify = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "StrongPassword#2026!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}
