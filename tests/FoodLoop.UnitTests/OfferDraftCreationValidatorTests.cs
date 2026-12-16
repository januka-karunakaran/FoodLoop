using FoodLoop.Api.Endpoints;
using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class OfferDraftCreationValidatorTests
{
    [Fact]
    public void Validator_ShouldAcceptValidDraftAndRejectInvalidInputs()
    {
        var validator = new CreateDraftOfferRequestValidator();

        var valid = new CreateDraftOfferRequest(
            Guid.NewGuid(),
            "Evening Bread Batch",
            "Assorted loaves",
            FoodCategory.BakeryAndPastry,
            MeasurementUnit.Loaf,
            24m);
        Assert.True(validator.Validate(valid).IsValid);

        var incompatible = valid with { Unit = MeasurementUnit.Liter };
        Assert.False(validator.Validate(incompatible).IsValid);

        var emptyOrg = valid with { DonorOrganizationId = Guid.Empty };
        Assert.False(validator.Validate(emptyOrg).IsValid);

        var nonPositive = valid with { TotalQuantity = 0m };
        Assert.False(validator.Validate(nonPositive).IsValid);

        var shortTitle = valid with { Title = "Hi" };
        Assert.False(validator.Validate(shortTitle).IsValid);
    }
}
