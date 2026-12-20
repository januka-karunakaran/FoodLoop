using FoodLoop.Modules.Safety.Domain;

namespace FoodLoop.UnitTests;

public sealed class AllergenReferenceModelTests
{
    [Fact]
    public void Catalog_ShouldContainAllFourteenMajorAllergens()
    {
        Assert.Equal(14, AllergenReferenceCatalog.Items.Count);
        Assert.Equal(14, Enum.GetValues<MajorAllergen>().Length);
    }

    [Theory]
    [InlineData(AllergenDisclosureStatus.NotProvided)]
    [InlineData(AllergenDisclosureStatus.UnknownOrMayContainTraces)]
    public void Evaluate_WithNotProvidedOrUnknown_ShouldTreatAsPotentiallyContainingAllergens_AndNeverCertifyFree(
        AllergenDisclosureStatus status)
    {
        var eval = AllergenReferenceCatalog.Evaluate(status, null, "Shared prep table");

        Assert.True(eval.TreatAsPotentiallyContainingAllergens);
        Assert.False(eval.DonorReportedNoKnownAllergens);
        Assert.False(eval.PlatformCertifiesAllergenFree);
    }

    [Fact]
    public void Evaluate_WithDeclaredPresent_ShouldRequireAtLeastOneAllergenAndNeverCertifyFree()
    {
        Assert.Throws<ArgumentException>(() =>
            AllergenReferenceCatalog.Evaluate(AllergenDisclosureStatus.DeclaredPresent, []));

        var eval = AllergenReferenceCatalog.Evaluate(
            AllergenDisclosureStatus.DeclaredPresent,
            [MajorAllergen.Peanuts, MajorAllergen.Milk, MajorAllergen.Peanuts]);

        Assert.True(eval.IsExplicitlyDisclosed);
        Assert.True(eval.TreatAsPotentiallyContainingAllergens);
        Assert.False(eval.PlatformCertifiesAllergenFree);
        Assert.Equal([MajorAllergen.Milk, MajorAllergen.Peanuts], eval.DeclaredAllergens);
    }

    [Fact]
    public void Evaluate_WithDonorDeclaredNoneKnown_ShouldRejectPresentList_AndStillNeverCertifyAllergenFree()
    {
        Assert.Throws<ArgumentException>(() =>
            AllergenReferenceCatalog.Evaluate(
                AllergenDisclosureStatus.DonorDeclaredNoneKnown,
                [MajorAllergen.Eggs]));

        var eval = AllergenReferenceCatalog.Evaluate(
            AllergenDisclosureStatus.DonorDeclaredNoneKnown,
            null);

        Assert.True(eval.IsExplicitlyDisclosed);
        Assert.True(eval.DonorReportedNoKnownAllergens);
        Assert.False(eval.TreatAsPotentiallyContainingAllergens);
        Assert.False(eval.PlatformCertifiesAllergenFree);
        Assert.Contains("does not certify allergen-free", eval.AdvisoryNotice, StringComparison.OrdinalIgnoreCase);
    }
}
