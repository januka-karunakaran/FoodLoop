using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.Modules.Reporting.Application;

/// <summary>
/// Application service for scoped reporting, donation history, impact metrics, and audit queries.
/// </summary>
public interface IReportingService
{
    Task<Result<PagedDonationHistoryResponse>> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Result<PagedDonationHistoryResponse>> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

/// <summary>
/// Enforces tenant isolation and pagination bounds before delegating donation history queries.
/// </summary>
public sealed class ReportingService(
    IDonorOrganizationGuard donorGuard,
    IRecipientOrganizationGuard recipientGuard,
    IDonationHistoryReadSource historyReadSource) : IReportingService
{
    public const int MaxPageSize = 100;

    public async Task<Result<PagedDonationHistoryResponse>> GetDonorHistoryAsync(
        Guid donorOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var paginationError = ValidatePagination(page, pageSize);
        if (paginationError is not null)
        {
            return Result.Failure<PagedDonationHistoryResponse>(paginationError);
        }

        var access = await donorGuard.CheckDraftAccessAsync(donorOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == DonorOfferAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Donor organization was not found."));
        }

        if (access.Status != DonorOfferAccessStatus.Allowed)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.DonorAccessForbidden", access.FailureReason ?? "Actor is not authorized to view donor history for this organization."));
        }

        var response = await historyReadSource.GetDonorHistoryAsync(donorOrganizationId, page, pageSize, cancellationToken);
        return Result.Success(response);
    }

    public async Task<Result<PagedDonationHistoryResponse>> GetRecipientHistoryAsync(
        Guid recipientOrganizationId,
        Guid actorAccountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var paginationError = ValidatePagination(page, pageSize);
        if (paginationError is not null)
        {
            return Result.Failure<PagedDonationHistoryResponse>(paginationError);
        }

        var access = await recipientGuard.CheckDiscoveryAccessAsync(recipientOrganizationId, actorAccountId, cancellationToken);
        if (access.Status == RecipientDiscoveryAccessStatus.OrganizationNotFound)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.OrganizationNotFound", access.FailureReason ?? "Recipient organization was not found."));
        }

        if (access.Status != RecipientDiscoveryAccessStatus.Allowed)
        {
            return Result.Failure<PagedDonationHistoryResponse>(
                new Error("Reporting.RecipientAccessForbidden", access.FailureReason ?? "Actor is not authorized to view recipient history for this organization."));
        }

        var response = await historyReadSource.GetRecipientHistoryAsync(recipientOrganizationId, page, pageSize, cancellationToken);
        return Result.Success(response);
    }

    private static Error? ValidatePagination(int page, int pageSize)
    {
        if (page < 1)
        {
            return new Error("Reporting.InvalidPage", "Page must be greater than or equal to 1.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            return new Error("Reporting.InvalidPageSize", $"PageSize must be between 1 and {MaxPageSize}.");
        }

        return null;
    }
}
