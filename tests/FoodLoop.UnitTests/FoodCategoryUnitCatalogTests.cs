using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class FoodCategoryUnitCatalogTests
{
    [Theory]
    [InlineData(FoodCategory.PreparedMeals, MeasurementUnit.Portion)]
    [InlineData(FoodCategory.BakeryAndPastry, MeasurementUnit.Loaf)]
    [InlineData(FoodCategory.FreshProduce, MeasurementUnit.Kilogram)]
    [InlineData(FoodCategory.DairyAndChilled, MeasurementUnit.Liter)]
    [InlineData(FoodCategory.DryAndPackaged, MeasurementUnit.Pack)]
    [InlineData(FoodCategory.Beverages, MeasurementUnit.Milliliter)]
    public void ValidateCompatibility_WithCompatiblePairs_ShouldSucceed(FoodCategory category, MeasurementUnit unit)
    {
        Assert.True(FoodCategoryUnitCatalog.IsCompatible(category, unit));
        FoodCategoryUnitCatalog.ValidateCompatibility(category, unit);
    }

    [Theory]
    [InlineData(FoodCategory.PreparedMeals, MeasurementUnit.Liter)]
    [InlineData(FoodCategory.BakeryAndPastry, MeasurementUnit.Milliliter)]
    [InlineData(FoodCategory.FreshProduce, MeasurementUnit.Liter)]
    [InlineData(FoodCategory.DairyAndChilled, MeasurementUnit.Loaf)]
    [InlineData(FoodCategory.DryAndPackaged, MeasurementUnit.Liter)]
    [InlineData(FoodCategory.Beverages, MeasurementUnit.Kilogram)]
    public void ValidateCompatibility_WithIncompatiblePairs_ShouldThrowInvalidOperationException(
        FoodCategory category,
        MeasurementUnit unit)
    {
        Assert.False(FoodCategoryUnitCatalog.IsCompatible(category, unit));
        Assert.Throws<InvalidOperationException>(() =>
            FoodCategoryUnitCatalog.ValidateCompatibility(category, unit));
    }

    [Fact]
    public void ValidateCompatibility_WithUndefinedEnums_ShouldThrowArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FoodCategoryUnitCatalog.ValidateCompatibility((FoodCategory)999, MeasurementUnit.Kilogram));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FoodCategoryUnitCatalog.ValidateCompatibility(FoodCategory.FreshProduce, (MeasurementUnit)999));
    }
}
