using FoodLoop.Modules.Organizations.Domain;
using FoodLoop.Modules.Organizations.Persistence;
using FoodLoop.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace FoodLoop.Modules.Organizations.Application;

public sealed record CreateOrganizationRequest(
    string Name,
    OrganizationType Type,
    string? RegistrationNumber = null);

public sealed record OrganizationSummaryResponse(
    Guid Id,
    string Name,
    OrganizationType Type,
    OrganizationVerificationStatus VerificationStatus,
    string? RegistrationNumber,
    OrganizationRole MyRole,
    DateTimeOffset CreatedAtUtc);

public interface IOrganizationService
{
    Task<Result<OrganizationSummaryResponse>> CreateAsync(
        Guid creatorAccountId,
        CreateOrganizationRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationSummaryResponse>> GetMyOrganizationsAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Manages transactional organization creation and owner membership assignment.
/// </summary>
public sealed class OrganizationService(
    OrganizationsDbContext dbContext,
    TimeProvider timeProvider) : IOrganizationService
{
    public async Task<Result<OrganizationSummaryResponse>> CreateAsync(
        Guid creatorAccountId,
        CreateOrganizationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (creatorAccountId == Guid.Empty)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_actor", "Authenticated account identifier is required."));
        }

        Organization organization;
        try
        {
            organization = Organization.Create(
                request.Name,
                request.Type,
                creatorAccountId,
                request.RegistrationNumber,
                timeProvider.GetUtcNow());
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.invalid_input", ex.Message));
        }

        var duplicateExists = await dbContext.Organizations
            .AsNoTracking()
            .AnyAsync(o => o.NormalizedName == organization.NormalizedName, cancellationToken);

        if (duplicateExists)
        {
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.duplicate_name", "An organization with this name already exists."));
        }

        var membership = OrganizationMembership.CreateOwner(
            organization.Id,
            creatorAccountId,
            organization.CreatedAtUtc);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Organizations.Add(organization);
            await dbContext.SaveChangesAsync(cancellationToken);

            dbContext.Memberships.Add(membership);
            await dbContext.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<OrganizationSummaryResponse>(
                new Error("organizations.conflict", "Organization or membership could not be created due to a conflict."));
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return Result.Success(new OrganizationSummaryResponse(
            organization.Id,
            organization.Name,
            organization.Type,
            organization.VerificationStatus,
            organization.RegistrationNumber,
            membership.Role,
            organization.CreatedAtUtc));
    }

    public async Task<IReadOnlyList<OrganizationSummaryResponse>> GetMyOrganizationsAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty)
        {
            return [];
        }

        return await (
            from membership in dbContext.Memberships.AsNoTracking()
            join organization in dbContext.Organizations.AsNoTracking()
                on membership.OrganizationId equals organization.Id
            where membership.AccountId == accountId && membership.Status == MembershipStatus.Active
            orderby organization.CreatedAtUtc descending
            select new OrganizationSummaryResponse(
                organization.Id,
                organization.Name,
                organization.Type,
                organization.VerificationStatus,
                organization.RegistrationNumber,
                membership.Role,
                organization.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }
}
