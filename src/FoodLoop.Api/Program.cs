using System.Text;
using Asp.Versioning;
using FluentValidation;
using FoodLoop.Api.Configuration;
using FoodLoop.Api.Conventions;
using FoodLoop.Api.Endpoints;
using FoodLoop.Api.Hubs;
using FoodLoop.Api.Health;
using FoodLoop.Api.Options;
using FoodLoop.Api.Services;
using FoodLoop.Infrastructure;
using FoodLoop.Infrastructure.BackgroundJobs;
using FoodLoop.Modules.Claims;
using FoodLoop.Modules.Discovery;
using FoodLoop.Modules.Identity;
using FoodLoop.Modules.Moderation;
using FoodLoop.Modules.Notifications;
using FoodLoop.Modules.Offers;
using FoodLoop.Modules.Organizations;
using FoodLoop.Modules.Pickup;
using FoodLoop.Modules.Reporting;
using FoodLoop.Modules.Safety;
using FoodLoop.SharedKernel;
using Hangfire;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using FoodLoop.Modules.Identity.Application;
using FoodLoop.Modules.Identity.Domain;
using FoodLoop.Modules.Identity.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFoodLoopConfiguration(builder.Configuration);

var databaseOptions = builder.Configuration
    .GetSection(DatabaseOptions.SectionName)
    .Get<DatabaseOptions>() ?? new DatabaseOptions();
builder.Services.AddFoodLoopPersistence(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddFoodLoopPrivateObjectStorage(options =>
    builder.Configuration.GetSection(FoodLoop.Infrastructure.Storage.PrivateObjectStorageOptions.SectionName).Bind(options));
builder.Services.AddIdentityModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddOrganizationsModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddOptions<FoodLoop.Modules.Organizations.Infrastructure.OrganizationsStorageOptions>()
    .BindConfiguration(FoodLoop.Modules.Organizations.Infrastructure.OrganizationsStorageOptions.SectionName);
builder.Services.AddOffersModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddSafetyModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddDiscoveryModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddClaimsModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddPickupModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddModerationModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddNotificationsModule(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);
builder.Services.AddReportingModule();
builder.Services.AddOptions<FoodLoop.Modules.Reporting.Options.ImpactEstimateOptions>()
    .BindConfiguration(FoodLoop.Modules.Reporting.Options.ImpactEstimateOptions.SectionName);
builder.Services.AddOptions<FoodLoop.Modules.Safety.Options.SafetyValidationOptions>()
    .BindConfiguration(FoodLoop.Modules.Safety.Options.SafetyValidationOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<FoodLoop.Modules.Claims.Application.ClaimOptions>()
    .BindConfiguration(FoodLoop.Modules.Claims.Application.ClaimOptions.SectionName);
builder.Services.AddOptions<FoodLoop.Modules.Notifications.Options.NotificationEmailOptions>()
    .BindConfiguration(FoodLoop.Modules.Notifications.Options.NotificationEmailOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

var jwtOptions = builder.Configuration
    .GetSection(JwtOptions.SectionName)
    .Get<JwtOptions>() ?? new JwtOptions();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments(NotificationHub.HubPath))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var sub = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                var sid = context.Principal?.FindFirst(JwtTokenService.SessionIdClaimType)?.Value;

                if (!Guid.TryParse(sub, out var accountId) || !Guid.TryParse(sid, out var familyId))
                {
                    context.Fail("Missing required session claims.");
                    return;
                }

                var sessionService = context.HttpContext.RequestServices.GetRequiredService<ITokenSessionService>();
                var isActive = await sessionService.IsSessionActiveAsync(
                    familyId,
                    accountId,
                    context.HttpContext.RequestAborted);

                if (!isActive)
                {
                    context.Fail("Session has been revoked or expired.");
                }
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    options.AddPolicy(AuthorizationPolicies.RequireDonor, policy =>
        policy.RequireRole(nameof(PlatformRole.Donor)));

    options.AddPolicy(AuthorizationPolicies.RequireRecipientOrganization, policy =>
        policy.RequireRole(nameof(PlatformRole.RecipientOrganization)));

    options.AddPolicy(AuthorizationPolicies.RequireCollector, policy =>
        policy.RequireRole(nameof(PlatformRole.Collector)));

    options.AddPolicy(AuthorizationPolicies.RequireAdministrator, policy =>
        policy.RequireRole(nameof(PlatformRole.Administrator)));
});

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    options.ApiVersionReader = ApiVersionReader.Combine(
        new UrlSegmentApiVersionReader(),
        new HeaderApiVersionReader("X-Api-Version"));
});

builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessHealthCheck>("postgres", tags: ["ready"]);
builder.Services.AddScoped<IInventoryReconciliationService, InventoryReconciliationService>();
builder.Services.AddFoodLoopHangfire(builder.Configuration, databaseOptions.ConnectionString);

var rateLimitOptions = builder.Configuration
    .GetSection(AuthRateLimitOptions.SectionName)
    .Get<AuthRateLimitOptions>() ?? new AuthRateLimitOptions();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many requests. Please try again later.",
            Type = "https://httpstatuses.io/429",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
        await context.HttpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    };

    options.AddPolicy("auth-strict", httpContext =>
    {
        var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimitOptions.PermitLimit,
            Window = TimeSpan.FromSeconds(rateLimitOptions.WindowSeconds),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
});

builder.Services.AddSignalR();
builder.Services.AddSingleton<FoodLoop.SharedKernel.Contracts.INotificationRealtimePusher, SignalRNotificationPusher>();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseFoodLoopHangfireDashboard(builder.Configuration);

if (app.Services.GetService<IRecurringJobManager>() is { } recurringJobs)
{
    recurringJobs.AddOrUpdate<FoodLoop.Modules.Claims.Application.IReservationExpiryService>(
        "claims-expire-reservations",
        service => service.ProcessExpiredReservationsAsync(CancellationToken.None),
        Cron.Minutely());
    recurringJobs.AddOrUpdate<FoodLoop.Modules.Offers.Application.IOfferExpiryService>(
        "offers-expire-offers",
        service => service.ProcessExpiredOffersAsync(CancellationToken.None),
        Cron.Minutely());
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

string[] registeredModules =
[
    IdentityModule.Name,
    OrganizationsModule.Name,
    OffersModule.Name,
    SafetyModule.Name,
    DiscoveryModule.Name,
    ClaimsModule.Name,
    PickupModule.Name,
    ModerationModule.Name,
    NotificationsModule.Name,
    ReportingModule.Name
];

var versionSet = app.NewApiVersionSet()
    .HasApiVersion(new ApiVersion(1, 0))
    .ReportApiVersions()
    .Build();

var v1 = app.MapGroup("/api/v{version:apiVersion}")
    .WithApiVersionSet(versionSet)
    .MapToApiVersion(new ApiVersion(1, 0));

v1.MapIdentityEndpoints();
v1.MapOrganizationsEndpoints();
v1.MapOffersEndpoints();
v1.MapSafetyEndpoints();
v1.MapDiscoveryEndpoints();
v1.MapClaimsEndpoints();
v1.MapPickupEndpoints();
v1.MapModerationEndpoints();
v1.MapNotificationsEndpoints();
v1.MapReportingEndpoints();

v1.MapGet("/admin/inventory/reconciliation", async (
        IInventoryReconciliationService reconciliationService,
        CancellationToken cancellationToken) =>
    {
        var report = await reconciliationService.DiagnoseAsync(cancellationToken);
        return Results.Ok(report);
    })
    .RequireAuthorization(new AuthorizeAttribute { Roles = "Administrator" });

v1.MapGet("/system/info", () => Results.Ok(Result.Success(new
{
    service = "FoodLoop.Api",
    apiVersion = "1.0",
    modules = registeredModules
}).Value)).AllowAnonymous();

v1.MapPost("/system/validate-contract", (ContractProbeRequest request) => Results.Ok(new
{
    accepted = true,
    name = request.Name
})).AddEndpointFilter<ValidationFilter<ContractProbeRequest>>().AllowAnonymous();

app.MapFoodLoopHealthEndpoints();
app.MapHub<NotificationHub>(NotificationHub.HubPath);

app.MapGet("/", () => Results.Ok(Result.Success(new
{
    service = "FoodLoop.Api",
    status = "bootstrapping",
    modules = registeredModules
}).Value)).AllowAnonymous();

app.Run();

/// <summary>
/// Contract probe request used to verify FluentValidation and ProblemDetails conventions.
/// </summary>
public sealed record ContractProbeRequest(string Name);

/// <summary>
/// Validator for <see cref="ContractProbeRequest"/>.
/// </summary>
public sealed class ContractProbeRequestValidator : AbstractValidator<ContractProbeRequest>
{
    public ContractProbeRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(64);
    }
}

/// <summary>
/// Entry point marker for integration testing.
/// </summary>
public partial class Program;
