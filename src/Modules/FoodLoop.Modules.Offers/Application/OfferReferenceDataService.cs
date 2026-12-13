using FoodLoop.Modules.Offers.Domain;
using FoodLoop.Modules.Offers.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Offers.Application;

public sealed record FoodCategoryReferenceDto(
    FoodCategory Category,
    string Code,
    string DisplayName,
    bool RequiresColdChainByDefault,
    IReadOnlyList<string> AllowedUnits);

public sealed record MeasurementUnitReferenceDto(
    MeasurementUnit Unit,
    string Code,
    string Symbol,
    string DisplayName);

public sealed record OffersReferenceDataResponse(
    IReadOnlyList<FoodCategoryReferenceDto> Categories,
    IReadOnlyList<MeasurementUnitReferenceDto> Units);

public interface IOfferReferenceDataService
{
    Task<OffersReferenceDataResponse> GetReferenceDataAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Queries canonical food category and measurement unit reference data from PostgreSQL.
/// </summary>
public sealed class OfferReferenceDataService(OffersDbContext dbContext) : IOfferReferenceDataService
{
    public async Task<OffersReferenceDataResponse> GetReferenceDataAsync(CancellationToken cancellationToken)
    {
        var categories = await dbContext.FoodCategories
            .AsNoTracking()
            .OrderBy(c => c.Code)
            .Select(c => new FoodCategoryReferenceDto(
                c.Category,
                c.Code,
                c.DisplayName,
                c.RequiresColdChainByDefault,
                c.AllowedUnitsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToListAsync(cancellationToken);

        var units = await dbContext.MeasurementUnits
            .AsNoTracking()
            .OrderBy(u => u.Code)
            .Select(u => new MeasurementUnitReferenceDto(
                u.Unit,
                u.Code,
                u.Symbol,
                u.DisplayName))
            .ToListAsync(cancellationToken);

        return new OffersReferenceDataResponse(categories, units);
    }
}
