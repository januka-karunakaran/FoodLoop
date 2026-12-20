namespace FoodLoop.Modules.Safety.Domain;

public sealed record AllergenReferenceItem(
    MajorAllergen Allergen,
    string Code,
    string DisplayName);

public sealed record AllergenDisclosureEvaluation(
    AllergenDisclosureStatus Status,
    IReadOnlyList<MajorAllergen> DeclaredAllergens,
    bool IsExplicitlyDisclosed,
    bool TreatAsPotentiallyContainingAllergens,
    bool DonorReportedNoKnownAllergens,
    bool PlatformCertifiesAllergenFree,
    string AdvisoryNotice);

/// <summary>
/// Authoritative allergen reference catalog and non-inference evaluation rules.
/// </summary>
public static class AllergenReferenceCatalog
{
    public static IReadOnlyList<AllergenReferenceItem> Items { get; } =
    [
        new(MajorAllergen.Milk, "MILK", "Milk & Dairy"),
        new(MajorAllergen.Eggs, "EGGS", "Eggs"),
        new(MajorAllergen.Fish, "FISH", "Fish"),
        new(MajorAllergen.CrustaceanShellfish, "CRUSTACEAN_SHELLFISH", "Crustacean Shellfish"),
        new(MajorAllergen.TreeNuts, "TREE_NUTS", "Tree Nuts"),
        new(MajorAllergen.Peanuts, "PEANUTS", "Peanuts"),
        new(MajorAllergen.WheatGluten, "WHEAT_GLUTEN", "Wheat & Gluten"),
        new(MajorAllergen.Soybeans, "SOYBEANS", "Soybeans"),
        new(MajorAllergen.Sesame, "SESAME", "Sesame"),
        new(MajorAllergen.Mustard, "MUSTARD", "Mustard"),
        new(MajorAllergen.Celery, "CELERY", "Celery"),
        new(MajorAllergen.Sulfites, "SULFITES", "Sulfites"),
        new(MajorAllergen.Lupin, "LUPIN", "Lupin"),
        new(MajorAllergen.Molluscs, "MOLLUSCS", "Molluscs")
    ];

    public static AllergenDisclosureEvaluation Evaluate(
        AllergenDisclosureStatus status,
        IReadOnlyCollection<MajorAllergen>? declaredAllergens,
        string? notes = null)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported allergen disclosure status.");
        }

        var distinctAllergens = (declaredAllergens ?? [])
            .Where(Enum.IsDefined)
            .Distinct()
            .OrderBy(a => (int)a)
            .ToArray();

        if (declaredAllergens is not null && distinctAllergens.Length != declaredAllergens.Distinct().Count())
        {
            throw new ArgumentException("One or more allergen values are invalid.", nameof(declaredAllergens));
        }

        return status switch
        {
            AllergenDisclosureStatus.NotProvided => new AllergenDisclosureEvaluation(
                AllergenDisclosureStatus.NotProvided,
                distinctAllergens,
                IsExplicitlyDisclosed: false,
                TreatAsPotentiallyContainingAllergens: true,
                DonorReportedNoKnownAllergens: false,
                PlatformCertifiesAllergenFree: false,
                AdvisoryNotice: "Allergen information was not provided by the donor. Never assume this food is allergen-free."),

            AllergenDisclosureStatus.UnknownOrMayContainTraces => new AllergenDisclosureEvaluation(
                AllergenDisclosureStatus.UnknownOrMayContainTraces,
                distinctAllergens,
                IsExplicitlyDisclosed: true,
                TreatAsPotentiallyContainingAllergens: true,
                DonorReportedNoKnownAllergens: false,
                PlatformCertifiesAllergenFree: false,
                AdvisoryNotice: string.IsNullOrWhiteSpace(notes)
                    ? "Donor declared allergen content is unknown or cross-contact may occur."
                    : $"Donor declared allergen content unknown/cross-contact: {notes.Trim()}"),

            AllergenDisclosureStatus.DeclaredPresent => BuildDeclaredPresent(distinctAllergens, notes),

            AllergenDisclosureStatus.DonorDeclaredNoneKnown => BuildDonorDeclaredNoneKnown(distinctAllergens, notes),

            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported allergen disclosure status.")
        };
    }

    private static AllergenDisclosureEvaluation BuildDeclaredPresent(
        MajorAllergen[] distinctAllergens,
        string? notes)
    {
        if (distinctAllergens.Length == 0)
        {
            throw new ArgumentException(
                "At least one major allergen must be specified when status is DeclaredPresent.",
                nameof(distinctAllergens));
        }

        var noteSuffix = string.IsNullOrWhiteSpace(notes) ? string.Empty : $" Notes: {notes.Trim()}";
        return new AllergenDisclosureEvaluation(
            AllergenDisclosureStatus.DeclaredPresent,
            distinctAllergens,
            IsExplicitlyDisclosed: true,
            TreatAsPotentiallyContainingAllergens: true,
            DonorReportedNoKnownAllergens: false,
            PlatformCertifiesAllergenFree: false,
            AdvisoryNotice: $"Donor declared allergens present: {string.Join(", ", distinctAllergens)}.{noteSuffix}");
    }

    private static AllergenDisclosureEvaluation BuildDonorDeclaredNoneKnown(
        MajorAllergen[] distinctAllergens,
        string? notes)
    {
        if (distinctAllergens.Length > 0)
        {
            throw new ArgumentException(
                "Cannot specify present allergens when status is DonorDeclaredNoneKnown.",
                nameof(distinctAllergens));
        }

        var noteSuffix = string.IsNullOrWhiteSpace(notes) ? string.Empty : $" Notes: {notes.Trim()}";
        return new AllergenDisclosureEvaluation(
            AllergenDisclosureStatus.DonorDeclaredNoneKnown,
            [],
            IsExplicitlyDisclosed: true,
            TreatAsPotentiallyContainingAllergens: false,
            DonorReportedNoKnownAllergens: true,
            PlatformCertifiesAllergenFree: false,
            AdvisoryNotice: $"Donor reported no known major allergens; FoodLoop does not certify allergen-free status.{noteSuffix}");
    }
}
