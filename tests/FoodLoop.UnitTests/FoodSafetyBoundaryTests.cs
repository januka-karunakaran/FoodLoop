using FoodLoop.Modules.Offers.Application;
using FoodLoop.Modules.Safety.Domain;
using FoodLoop.Modules.Safety.Options;

namespace FoodLoop.UnitTests;

public sealed class FoodSafetyBoundaryTests
{
    [Fact]
    public void PublicSafetyContract_NeverCertifiesFoodSafety()
    {
        Assert.False(string.IsNullOrWhiteSpace(PublicOfferSafetyDisclosure.DefaultNonCertificationNotice));
        Assert.Contains("does not inspect, test, or certify food safety", PublicOfferSafetyDisclosure.DefaultNonCertificationNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AllergenCatalog_PreservesNotProvidedDistinctFromDeclaredNoneKnown()
    {
        Assert.Equal(14, AllergenReferenceCatalog.Items.Count);
        Assert.NotEqual(AllergenDisclosureStatus.NotProvided, AllergenDisclosureStatus.DonorDeclaredNoneKnown);
        Assert.NotEqual(AllergenDisclosureStatus.UnknownOrMayContainTraces, AllergenDisclosureStatus.DonorDeclaredNoneKnown);
    }

    [Fact]
    public void SafetyValidationOptions_EnforceStrictDefaults()
    {
        var defaults = new SafetyValidationOptions();
        Assert.True(defaults.RequireDonorSafetyAttestation);
        Assert.True(defaults.RequireAllergenInfo);
        Assert.True(defaults.RequirePreparedTimestampForPreparedMeals);
        Assert.True(defaults.EnforceColdChainStorageForPerishables);
        Assert.Equal(24, defaults.MaxPreparedAgeHoursForPreparedMeals);
        Assert.Equal(30, defaults.MinRemainingShelfLifeMinutesAtPublish);
    }

    [Fact]
    public void PilotPolicyGuide_ExistsAndDocumentsPendingLocalReviewBlock()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var guidePath = Path.Combine(root, "docs", "safety", "pilot-policy-configuration-guide.md");

        Assert.True(File.Exists(guidePath), $"Expected guide at {guidePath}");
        var content = File.ReadAllText(guidePath);
        Assert.Contains("Real-Food Operation Blocked Pending Local Review", content, StringComparison.Ordinal);
        Assert.Contains("does not inspect, test, verify, or certify food safety", content, StringComparison.OrdinalIgnoreCase);
    }
}
