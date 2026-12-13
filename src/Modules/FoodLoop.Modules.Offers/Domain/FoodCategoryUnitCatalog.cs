namespace FoodLoop.Modules.Offers.Domain;

public sealed class FoodCategoryDefinition
{
    private FoodCategoryDefinition()
    {
    }

    internal FoodCategoryDefinition(
        FoodCategory category,
        string code,
        string displayName,
        bool requiresColdChainByDefault,
        string allowedUnitsCsv)
    {
        Category = category;
        Code = code;
        DisplayName = displayName;
        RequiresColdChainByDefault = requiresColdChainByDefault;
        AllowedUnitsCsv = allowedUnitsCsv;
    }

    public FoodCategory Category { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public bool RequiresColdChainByDefault { get; private set; }

    public string AllowedUnitsCsv { get; private set; } = string.Empty;
}

public sealed class MeasurementUnitDefinition
{
    private MeasurementUnitDefinition()
    {
    }

    internal MeasurementUnitDefinition(
        MeasurementUnit unit,
        string code,
        string symbol,
        string displayName)
    {
        Unit = unit;
        Code = code;
        Symbol = symbol;
        DisplayName = displayName;
    }

    public MeasurementUnit Unit { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Symbol { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;
}

/// <summary>
/// Authoritative catalog of food categories, measurement units, and category-to-unit compatibility rules.
/// </summary>
public static class FoodCategoryUnitCatalog
{
    private static readonly Dictionary<FoodCategory, HashSet<MeasurementUnit>> CompatibilityMap = new()
    {
        [FoodCategory.PreparedMeals] = [MeasurementUnit.Portion, MeasurementUnit.Pack, MeasurementUnit.Kilogram, MeasurementUnit.Gram],
        [FoodCategory.BakeryAndPastry] = [MeasurementUnit.Loaf, MeasurementUnit.Pack, MeasurementUnit.Portion, MeasurementUnit.Kilogram, MeasurementUnit.Gram],
        [FoodCategory.FreshProduce] = [MeasurementUnit.Kilogram, MeasurementUnit.Gram, MeasurementUnit.Crate, MeasurementUnit.Pack],
        [FoodCategory.DairyAndChilled] = [MeasurementUnit.Liter, MeasurementUnit.Milliliter, MeasurementUnit.Kilogram, MeasurementUnit.Gram, MeasurementUnit.Pack],
        [FoodCategory.DryAndPackaged] = [MeasurementUnit.Kilogram, MeasurementUnit.Gram, MeasurementUnit.Pack, MeasurementUnit.Crate],
        [FoodCategory.Beverages] = [MeasurementUnit.Liter, MeasurementUnit.Milliliter, MeasurementUnit.Pack, MeasurementUnit.Crate]
    };

    public static IReadOnlyList<FoodCategoryDefinition> Categories { get; } =
    [
        new(FoodCategory.PreparedMeals, "PREPARED_MEALS", "Prepared Meals", true, "Portion,Pack,Kilogram,Gram"),
        new(FoodCategory.BakeryAndPastry, "BAKERY_PASTRY", "Bakery & Pastry", false, "Loaf,Pack,Portion,Kilogram,Gram"),
        new(FoodCategory.FreshProduce, "FRESH_PRODUCE", "Fresh Produce", false, "Kilogram,Gram,Crate,Pack"),
        new(FoodCategory.DairyAndChilled, "DAIRY_CHILLED", "Dairy & Chilled", true, "Liter,Milliliter,Kilogram,Gram,Pack"),
        new(FoodCategory.DryAndPackaged, "DRY_PACKAGED", "Dry & Packaged", false, "Kilogram,Gram,Pack,Crate"),
        new(FoodCategory.Beverages, "BEVERAGES", "Beverages", false, "Liter,Milliliter,Pack,Crate")
    ];

    public static IReadOnlyList<MeasurementUnitDefinition> Units { get; } =
    [
        new(MeasurementUnit.Kilogram, "KG", "kg", "Kilogram"),
        new(MeasurementUnit.Gram, "G", "g", "Gram"),
        new(MeasurementUnit.Liter, "L", "L", "Liter"),
        new(MeasurementUnit.Milliliter, "ML", "mL", "Milliliter"),
        new(MeasurementUnit.Portion, "PORTION", "portion", "Portion"),
        new(MeasurementUnit.Pack, "PACK", "pack", "Pack"),
        new(MeasurementUnit.Loaf, "LOAF", "loaf", "Loaf"),
        new(MeasurementUnit.Crate, "CRATE", "crate", "Crate")
    ];

    public static bool IsCompatible(FoodCategory category, MeasurementUnit unit) =>
        Enum.IsDefined(category) &&
        Enum.IsDefined(unit) &&
        CompatibilityMap.TryGetValue(category, out var allowed) &&
        allowed.Contains(unit);

    public static void ValidateCompatibility(FoodCategory category, MeasurementUnit unit)
    {
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported food category.");
        }

        if (!Enum.IsDefined(unit))
        {
            throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unsupported measurement unit.");
        }

        if (!IsCompatible(category, unit))
        {
            throw new InvalidOperationException(
                $"Measurement unit '{unit}' is not compatible with food category '{category}'.");
        }
    }

    public static IReadOnlyCollection<MeasurementUnit> GetAllowedUnits(FoodCategory category)
    {
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported food category.");
        }

        return CompatibilityMap[category];
    }
}
