using FoodLoop.Modules.Discovery.Domain;

namespace FoodLoop.UnitTests;

public sealed class RecipientServiceAreaGeometryTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateRadius_WithValidInputs_PopulatesWgs84CenterPoint()
    {
        var result = RecipientServiceArea.CreateRadius(
            Guid.NewGuid(),
            6.9271,
            79.8612,
            5000,
            Guid.NewGuid(),
            FixedNow);

        Assert.True(result.IsSuccess);
        Assert.Equal(ServiceAreaMode.Radius, result.Value.Mode);
        Assert.Equal(4326, result.Value.CenterPoint.SRID);
        Assert.Equal(79.8612, result.Value.CenterPoint.X, 6);
        Assert.Equal(6.9271, result.Value.CenterPoint.Y, 6);
        Assert.Equal(5000, result.Value.RadiusMeters);
        Assert.Null(result.Value.ServicePolygon);
    }

    [Theory]
    [InlineData(-90.1, 79.8, 5000, "discovery.invalid_latitude")]
    [InlineData(90.1, 79.8, 5000, "discovery.invalid_latitude")]
    [InlineData(double.NaN, 79.8, 5000, "discovery.invalid_latitude")]
    [InlineData(6.9, -180.1, 5000, "discovery.invalid_longitude")]
    [InlineData(6.9, 180.1, 5000, "discovery.invalid_longitude")]
    [InlineData(6.9, 79.8, 499, "discovery.invalid_radius")]
    [InlineData(6.9, 79.8, 100_001, "discovery.invalid_radius")]
    public void CreateRadius_RejectsOutOfBoundsCoordinatesAndRadius(
        double lat,
        double lon,
        double radius,
        string expectedCode)
    {
        var result = RecipientServiceArea.CreateRadius(
            Guid.NewGuid(),
            lat,
            lon,
            radius,
            Guid.NewGuid(),
            FixedNow);

        Assert.True(result.IsFailure);
        Assert.Equal(expectedCode, result.Error.Code);
    }

    [Fact]
    public void CreatePolygon_WithValidVertices_AutoClosesAndComputesCentroid()
    {
        var vertices = new[]
        {
            new GeoCoordinate(6.90, 79.85),
            new GeoCoordinate(6.95, 79.85),
            new GeoCoordinate(6.95, 79.90),
            new GeoCoordinate(6.90, 79.90)
        };

        var result = RecipientServiceArea.CreatePolygon(
            Guid.NewGuid(),
            vertices,
            Guid.NewGuid(),
            FixedNow);

        Assert.True(result.IsSuccess);
        Assert.Equal(ServiceAreaMode.Polygon, result.Value.Mode);
        Assert.NotNull(result.Value.ServicePolygon);
        Assert.Equal(4326, result.Value.ServicePolygon!.SRID);
        Assert.True(result.Value.ServicePolygon.IsValid);
        Assert.Null(result.Value.RadiusMeters);
    }

    [Fact]
    public void CreatePolygon_RejectsSelfIntersectingCollinearAndTooFewVertices()
    {
        // Too few vertices
        var tooFew = RecipientServiceArea.CreatePolygon(
            Guid.NewGuid(),
            [new GeoCoordinate(6.90, 79.85), new GeoCoordinate(6.95, 79.85)],
            Guid.NewGuid(),
            FixedNow);
        Assert.Equal("discovery.invalid_polygon", tooFew.Error.Code);

        // Collinear (zero area)
        var collinear = RecipientServiceArea.CreatePolygon(
            Guid.NewGuid(),
            [new GeoCoordinate(6.90, 79.85), new GeoCoordinate(6.91, 79.85), new GeoCoordinate(6.92, 79.85)],
            Guid.NewGuid(),
            FixedNow);
        Assert.Equal("discovery.invalid_polygon", collinear.Error.Code);

        // Self-intersecting bowtie
        var bowtie = RecipientServiceArea.CreatePolygon(
            Guid.NewGuid(),
            [
                new GeoCoordinate(6.90, 79.85),
                new GeoCoordinate(6.95, 79.90),
                new GeoCoordinate(6.95, 79.85),
                new GeoCoordinate(6.90, 79.90)
            ],
            Guid.NewGuid(),
            FixedNow);
        Assert.Equal("discovery.invalid_polygon", bowtie.Error.Code);
    }
}
