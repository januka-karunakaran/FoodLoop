using FoodLoop.Api.Configuration;
using FoodLoop.Api.Options;
using FoodLoop.Infrastructure;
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

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFoodLoopConfiguration(builder.Configuration);

var databaseOptions = builder.Configuration
    .GetSection(DatabaseOptions.SectionName)
    .Get<DatabaseOptions>() ?? new DatabaseOptions();
builder.Services.AddFoodLoopPersistence(
    databaseOptions.ConnectionString,
    databaseOptions.MaxPoolSize,
    databaseOptions.CommandTimeoutSeconds);

builder.Services.AddOpenApi();

var app = builder.Build();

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

app.MapGet("/", () => Results.Ok(Result.Success(new
{
    service = "FoodLoop.Api",
    status = "bootstrapping",
    modules = registeredModules
}).Value));

app.Run();

/// <summary>
/// Entry point marker for integration testing.
/// </summary>
public partial class Program;
