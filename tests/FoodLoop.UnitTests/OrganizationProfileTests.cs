using FoodLoop.Api.Endpoints;
using FoodLoop.Modules.Organizations.Application;
using FoodLoop.Modules.Organizations.Domain;

namespace FoodLoop.UnitTests;

public sealed class OrganizationProfileTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void UpdateProfile_WithValidMetadata_ShouldPopulateFieldsAndMarkComplete()
    {
        var org = Organization.Create("Kandy Bakery", OrganizationType.Donor, Guid.NewGuid(), null, FixedNow);
        Assert.False(org.HasCompleteProfileMetadata);

        var updatedAt = FixedNow.AddMinutes(5);
        org.UpdateProfile(
            "  42 Peradeniya Rd  ",
            "  Kandy  ",
            "  Kandy  ",
            "20000",
            "+94 81 222 3344",
            "ops@kandybakery.lk",
            "Kandy Municipal & Peradeniya corridor",
            7.2906,
            80.6337,
            updatedAt);

        Assert.True(org.HasCompleteProfileMetadata);
        Assert.Equal("42 Peradeniya Rd", org.AddressLine1);
        Assert.Equal("Kandy", org.City);
        Assert.Equal("20000", org.PostalCode);
        Assert.Equal(7.2906, org.Latitude);
        Assert.Equal(80.6337, org.Longitude);
        Assert.Equal(updatedAt, org.UpdatedAtUtc);
    }

    [Fact]
    public void UpdateProfile_WithOnlyLatitudeOrInvalidBounds_ShouldThrow()
    {
        var org = Organization.Create("Kandy Bakery", OrganizationType.Donor, Guid.NewGuid(), null, FixedNow);

        Assert.Throws<ArgumentException>(() =>
            org.UpdateProfile("Addr", "City", "District", null, "0771234567", "a@b.lk", "Area", 7.0, null, FixedNow));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            org.UpdateProfile("Addr", "City", "District", null, "0771234567", "a@b.lk", "Area", 95.0, 80.0, FixedNow));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            org.UpdateProfile("Addr", "City", "District", null, "0771234567", "a@b.lk", "Area", 7.0, -181.0, FixedNow));
    }

    [Fact]
    public void UpdateOrganizationProfileRequestValidator_ShouldRejectInvalidEmailAndMismatchedCoords()
    {
        var validator = new UpdateOrganizationProfileRequestValidator();

        var invalidEmail = new UpdateOrganizationProfileRequest(
            "42 Rd", "Colombo", "Colombo", null, "0771234567", "not-an-email", "Colombo 03", null, null);
        Assert.False(validator.Validate(invalidEmail).IsValid);

        var mismatchedCoords = new UpdateOrganizationProfileRequest(
            "42 Rd", "Colombo", "Colombo", null, "0771234567", "ops@org.lk", "Colombo 03", 6.9271, null);
        Assert.False(validator.Validate(mismatchedCoords).IsValid);

        var valid = new UpdateOrganizationProfileRequest(
            "42 Rd", "Colombo", "Colombo", "00300", "0771234567", "ops@org.lk", "Colombo 03", 6.9271, 79.8612);
        Assert.True(validator.Validate(valid).IsValid);
    }
}
