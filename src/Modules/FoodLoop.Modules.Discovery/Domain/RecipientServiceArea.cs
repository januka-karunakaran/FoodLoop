using FoodLoop.SharedKernel;
using NetTopologySuite.Geometries;

namespace FoodLoop.Modules.Discovery.Domain;

public enum ServiceAreaMode
{
    Radius = 1,
    Polygon = 2
}

public sealed record GeoCoordinate(double Latitude, double Longitude);

/// <summary>
/// Recipient organization geospatial service area supporting validated radius or polygon boundaries (WGS 84 / SRID 4326).
/// </summary>
public sealed class RecipientServiceArea
{
    public const double MinRadiusMeters = 500d;
    public const double MaxRadiusMeters = 100_000d;
    public const int MinPolygonDistinctVertices = 3;
    public const int MaxPolygonVertices = 100;

    private static readonly GeometryFactory Wgs84Factory = new(new PrecisionModel(), 4326);

    public Guid Id { get; private set; }
    public Guid RecipientOrganizationId { get; private set; }
    public ServiceAreaMode Mode { get; private set; }
    public double CenterLatitude { get; private set; }
    public double CenterLongitude { get; private set; }
    public Point CenterPoint { get; private set; } = null!;
    public double? RadiusMeters { get; private set; }
    public Polygon? ServicePolygon { get; private set; }
    public Guid UpdatedByAccountId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private RecipientServiceArea()
    {
    }

    public static Result<RecipientServiceArea> CreateRadius(
        Guid recipientOrganizationId,
        double centerLatitude,
        double centerLongitude,
        double radiusMeters,
        Guid actorAccountId,
        DateTimeOffset utcNow)
    {
        if (recipientOrganizationId == Guid.Empty)
        {
            return Result.Failure<RecipientServiceArea>(new Error("discovery.invalid_org", "RecipientOrganizationId is required."));
        }

        var coordCheck = ValidateCoordinate(centerLatitude, centerLongitude);
        if (coordCheck.IsFailure)
        {
            return Result.Failure<RecipientServiceArea>(coordCheck.Error);
        }

        if (!double.IsFinite(radiusMeters) || radiusMeters < MinRadiusMeters || radiusMeters > MaxRadiusMeters)
        {
            return Result.Failure<RecipientServiceArea>(new Error(
                "discovery.invalid_radius",
                $"Radius must be between {MinRadiusMeters} and {MaxRadiusMeters} meters."));
        }

        var point = Wgs84Factory.CreatePoint(new Coordinate(centerLongitude, centerLatitude));
        return Result.Success(new RecipientServiceArea
        {
            Id = Guid.NewGuid(),
            RecipientOrganizationId = recipientOrganizationId,
            Mode = ServiceAreaMode.Radius,
            CenterLatitude = centerLatitude,
            CenterLongitude = centerLongitude,
            CenterPoint = point,
            RadiusMeters = radiusMeters,
            ServicePolygon = null,
            UpdatedByAccountId = actorAccountId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        });
    }

    public static Result<RecipientServiceArea> CreatePolygon(
        Guid recipientOrganizationId,
        IReadOnlyList<GeoCoordinate> vertices,
        Guid actorAccountId,
        DateTimeOffset utcNow)
    {
        if (recipientOrganizationId == Guid.Empty)
        {
            return Result.Failure<RecipientServiceArea>(new Error("discovery.invalid_org", "RecipientOrganizationId is required."));
        }

        var polygonResult = BuildValidatedPolygon(vertices);
        if (polygonResult.IsFailure)
        {
            return Result.Failure<RecipientServiceArea>(polygonResult.Error);
        }

        var polygon = polygonResult.Value;
        var centroid = polygon.Centroid;
        centroid.SRID = 4326;

        return Result.Success(new RecipientServiceArea
        {
            Id = Guid.NewGuid(),
            RecipientOrganizationId = recipientOrganizationId,
            Mode = ServiceAreaMode.Polygon,
            CenterLatitude = centroid.Y,
            CenterLongitude = centroid.X,
            CenterPoint = centroid,
            RadiusMeters = null,
            ServicePolygon = polygon,
            UpdatedByAccountId = actorAccountId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        });
    }

    public Result UpdateRadius(
        double centerLatitude,
        double centerLongitude,
        double radiusMeters,
        Guid actorAccountId,
        DateTimeOffset utcNow)
    {
        var coordCheck = ValidateCoordinate(centerLatitude, centerLongitude);
        if (coordCheck.IsFailure)
        {
            return coordCheck;
        }

        if (!double.IsFinite(radiusMeters) || radiusMeters < MinRadiusMeters || radiusMeters > MaxRadiusMeters)
        {
            return Result.Failure(new Error(
                "discovery.invalid_radius",
                $"Radius must be between {MinRadiusMeters} and {MaxRadiusMeters} meters."));
        }

        Mode = ServiceAreaMode.Radius;
        CenterLatitude = centerLatitude;
        CenterLongitude = centerLongitude;
        CenterPoint = Wgs84Factory.CreatePoint(new Coordinate(centerLongitude, centerLatitude));
        RadiusMeters = radiusMeters;
        ServicePolygon = null;
        UpdatedByAccountId = actorAccountId;
        UpdatedAtUtc = utcNow;
        return Result.Success();
    }

    public Result UpdatePolygon(
        IReadOnlyList<GeoCoordinate> vertices,
        Guid actorAccountId,
        DateTimeOffset utcNow)
    {
        var polygonResult = BuildValidatedPolygon(vertices);
        if (polygonResult.IsFailure)
        {
            return Result.Failure(polygonResult.Error);
        }

        var polygon = polygonResult.Value;
        var centroid = polygon.Centroid;
        centroid.SRID = 4326;

        Mode = ServiceAreaMode.Polygon;
        CenterLatitude = centroid.Y;
        CenterLongitude = centroid.X;
        CenterPoint = centroid;
        RadiusMeters = null;
        ServicePolygon = polygon;
        UpdatedByAccountId = actorAccountId;
        UpdatedAtUtc = utcNow;
        return Result.Success();
    }

    public static Result ValidateCoordinate(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude < -90d || latitude > 90d)
        {
            return Result.Failure(new Error("discovery.invalid_latitude", "Latitude must be a finite value between -90 and 90."));
        }

        if (!double.IsFinite(longitude) || longitude < -180d || longitude > 180d)
        {
            return Result.Failure(new Error("discovery.invalid_longitude", "Longitude must be a finite value between -180 and 180."));
        }

        return Result.Success();
    }

    private static Result<Polygon> BuildValidatedPolygon(IReadOnlyList<GeoCoordinate> vertices)
    {
        if (vertices is null || vertices.Count < MinPolygonDistinctVertices)
        {
            return Result.Failure<Polygon>(new Error(
                "discovery.invalid_polygon",
                $"Polygon requires at least {MinPolygonDistinctVertices} vertices."));
        }

        if (vertices.Count > MaxPolygonVertices)
        {
            return Result.Failure<Polygon>(new Error(
                "discovery.invalid_polygon",
                $"Polygon cannot exceed {MaxPolygonVertices} vertices."));
        }

        foreach (var v in vertices)
        {
            var check = ValidateCoordinate(v.Latitude, v.Longitude);
            if (check.IsFailure)
            {
                return Result.Failure<Polygon>(check.Error);
            }
        }

        var coords = vertices.Select(v => new Coordinate(v.Longitude, v.Latitude)).ToList();
        if (!coords[0].Equals2D(coords[^1]))
        {
            coords.Add(coords[0]);
        }

        if (coords.Count < 4)
        {
            return Result.Failure<Polygon>(new Error("discovery.invalid_polygon", "Polygon ring must have at least 4 coordinates."));
        }

        var distinctCount = coords.Take(coords.Count - 1).Distinct().Count();
        if (distinctCount < MinPolygonDistinctVertices)
        {
            return Result.Failure<Polygon>(new Error(
                "discovery.invalid_polygon",
                "Polygon must contain at least 3 distinct vertices."));
        }

        try
        {
            var ring = Wgs84Factory.CreateLinearRing(coords.ToArray());
            var polygon = Wgs84Factory.CreatePolygon(ring);
            if (!polygon.IsValid || polygon.Area <= 0d)
            {
                return Result.Failure<Polygon>(new Error(
                    "discovery.invalid_polygon",
                    "Polygon geometry is self-intersecting or has zero area."));
            }

            return Result.Success(polygon);
        }
        catch (Exception)
        {
            return Result.Failure<Polygon>(new Error("discovery.invalid_polygon", "Invalid polygon geometry."));
        }
    }
}
