namespace FoodLoop.Modules.Safety.Domain;

/// <summary>
/// Explicit allergen disclosure state. Missing or unknown disclosures never imply allergen-free.
/// </summary>
public enum AllergenDisclosureStatus
{
    NotProvided = 0,
    UnknownOrMayContainTraces = 1,
    DeclaredPresent = 2,
    DonorDeclaredNoneKnown = 3
}
