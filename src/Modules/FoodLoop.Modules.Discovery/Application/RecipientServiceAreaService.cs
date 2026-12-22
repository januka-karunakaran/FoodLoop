using FoodLoop.Modules.Discovery.Domain;
using FoodLoop.Modules.Discovery.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Discovery.Application;

public sealed record UpsertRecipientServiceAreaRequest(
    ServiceAreaMode Mode,
    double? CenterLatitude,
    double? CenterLongitude,
    double? RadiusMeters,
    IReadOnlyList<GeoCoordinate>? PolygonVertices);

public sealed record RecipientServiceAreaResponse(
    Guid Id,
    Guid RecipientOrganizationId,
    ServiceAreaMode Mode,
    double CenterLatitude,
    double CenterLongitude,
    double? RadiusMeters,
    IReadOnlyList<GeoCoordinate>? PolygonVertices,
    DateTimeOffset UpdatedAtUtc);

public interface IRecipientServiceAreaService
{
    Task<Result<RecipientServiceAreaResponse>> UpsertAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        UpsertRecipientServiceAreaRequest request,
        CancellationToken cancellationToken);

    Task<Result<RecipientServiceAreaResponse>> GetByOrganizationIdAsync(
        Guid recipientOrganizationId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Persists and retrieves validated recipient geospatial service areas.
/// </summary>
public sealed class RecipientServiceAreaService(
    DiscoveryDbContext dbContext,
    TimeProvider timeProvider) : IRecipientServiceAreaService
{
    public async Task<Result<RecipientServiceAreaResponse>> UpsertAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        UpsertRecipientServiceAreaRequest request,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var existing = await dbContext.RecipientServiceAreas
            .FirstOrDefaultAsync(x => x.RecipientOrganizationId == recipientOrganizationId, cancellationToken);

        if (request.Mode == ServiceAreaMode.Radius)
        {
            if (!request.CenterLatitude.HasValue || !request.CenterLongitude.HasValue || !request.RadiusMeters.HasValue)
            {
                return Result.Failure<RecipientServiceAreaResponse>(
                    new Error("discovery.missing_radius_fields", "CenterLatitude, CenterLongitude, and RadiusMeters are required for Radius mode."));
            }

            if (existing is null)
            {
                var created = RecipientServiceArea.CreateRadius(
                    recipientOrganizationId,
                    request.CenterLatitude.Value,
                    request.CenterLongitude.Value,
                    request.RadiusMeters.Value,
                    actorAccountId,
                    now);

                if (created.IsFailure)
                {
                    return Result.Failure<RecipientServiceAreaResponse>(created.Error);
                }

                dbContext.RecipientServiceAreas.Add(created.Value);
                await dbContext.SaveChangesAsync(cancellationToken);
                return Result.Success(ToResponse(created.Value));
            }

            var updateResult = existing.UpdateRadius(
                request.CenterLatitude.Value,
                request.CenterLongitude.Value,
                request.RadiusMeters.Value,
                actorAccountId,
                now);
            if (updateResult.IsFailure)
            {
                return Result.Failure<RecipientServiceAreaResponse>(updateResult.Error);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success(ToResponse(existing));
        }

        if (request.Mode == ServiceAreaMode.Polygon)
        {
            if (request.PolygonVertices is null)
            {
                return Result.Failure<RecipientServiceAreaResponse>(
                    new Error("discovery.missing_polygon_vertices", "PolygonVertices are required for Polygon mode."));
            }

            if (existing is null)
            {
                var created = RecipientServiceArea.CreatePolygon(
                    recipientOrganizationId,
                    request.PolygonVertices,
                    actorAccountId,
                    now);

                if (created.IsFailure)
                {
                    return Result.Failure<RecipientServiceAreaResponse>(created.Error);
                }

                dbContext.RecipientServiceAreas.Add(created.Value);
                await dbContext.SaveChangesAsync(cancellationToken);
                return Result.Success(ToResponse(created.Value));
            }

            var updateResult = existing.UpdatePolygon(request.PolygonVertices, actorAccountId, now);
            if (updateResult.IsFailure)
            {
                return Result.Failure<RecipientServiceAreaResponse>(updateResult.Error);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success(ToResponse(existing));
        }

        return Result.Failure<RecipientServiceAreaResponse>(
            new Error("discovery.unsupported_mode", $"Unsupported service area mode '{request.Mode}'."));
    }

    public async Task<Result<RecipientServiceAreaResponse>> GetByOrganizationIdAsync(
        Guid recipientOrganizationId,
        CancellationToken cancellationToken)
    {
        var area = await dbContext.RecipientServiceAreas
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.RecipientOrganizationId == recipientOrganizationId, cancellationToken);

        if (area is null)
        {
            return Result.Failure<RecipientServiceAreaResponse>(
                new Error("discovery.service_area_not_found", $"Service area for organization '{recipientOrganizationId}' was not found."));
        }

        return Result.Success(ToResponse(area));
    }

    private static RecipientServiceAreaResponse ToResponse(RecipientServiceArea area)
    {
        IReadOnlyList<GeoCoordinate>? vertices = area.ServicePolygon?.ExteriorRing.Coordinates
            .Select(c => new GeoCoordinate(c.Y, c.X))
            .ToList();

        return new RecipientServiceAreaResponse(
            area.Id,
            area.RecipientOrganizationId,
            area.Mode,
            area.CenterLatitude,
            area.CenterLongitude,
            area.RadiusMeters,
            vertices,
            area.UpdatedAtUtc);
    }
}
