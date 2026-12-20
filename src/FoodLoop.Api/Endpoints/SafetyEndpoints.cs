using FoodLoop.Modules.Safety.Domain;

namespace FoodLoop.Api.Endpoints;

/// <summary>
/// Maps Safety module reference and disclosure endpoints onto the versioned API route group.
/// </summary>
public static class SafetyEndpoints
{
    public static RouteGroupBuilder MapSafetyEndpoints(this RouteGroupBuilder v1)
    {
        var safety = v1.MapGroup("/safety")
            .RequireAuthorization();

        safety.MapGet("/allergens", () => Results.Ok(new
        {
            allergens = AllergenReferenceCatalog.Items,
            disclosureStatuses = Enum.GetNames<AllergenDisclosureStatus>(),
            nonInferenceNotice = "Missing or unknown allergen disclosures never imply allergen-free food. FoodLoop does not certify food safety or allergen absence."
        })).AllowAnonymous();

        return v1;
    }
}
