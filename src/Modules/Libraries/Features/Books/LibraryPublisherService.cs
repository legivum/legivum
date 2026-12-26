using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

// Catalogues spell one publisher in many ways. Members who may edit books see
// the spellings of their library and can give several of them one name.
internal sealed class LibraryPublisherService(
    LegivumDbContext database,
    ICatalogPublisherNameStore publishers)
{
    internal const int MaximumListed = 1_000;
    internal const int MaximumRenamed = 50;

    internal async Task<LibraryPublisherResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryPublisherStatus access = await CheckAccessAsync(accountId, libraryId, cancellationToken);
        if (access != LibraryPublisherStatus.Ok)
        {
            return new(access);
        }
        IReadOnlyList<CatalogPublisherName> names = await publishers.ListAsync(
            libraryId,
            MaximumListed,
            cancellationToken);
        return new(
            LibraryPublisherStatus.Ok,
            List: new LibraryPublisherListResponse(
                [.. names.Select(name => new LibraryPublisherResponse(name.Name, name.BookCount))]));
    }

    internal async Task<LibraryPublisherResult> RenameAsync(
        Guid accountId,
        Guid libraryId,
        RenameLibraryPublishersRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        LibraryPublisherStatus access = await CheckAccessAsync(accountId, libraryId, cancellationToken);
        if (access != LibraryPublisherStatus.Ok)
        {
            return new(access);
        }
        if (request.Names is null or { Count: 0 or > MaximumRenamed } ||
            request.Names.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(request.NewName))
        {
            return new(LibraryPublisherStatus.Invalid);
        }
        try
        {
            int changed = await publishers.RenameAsync(
                libraryId,
                request.Names,
                request.NewName,
                cancellationToken);
            return new(LibraryPublisherStatus.Ok, Renamed: new RenameLibraryPublishersResponse(changed));
        }
        catch (ArgumentException)
        {
            return new(LibraryPublisherStatus.Invalid);
        }
    }

    private async Task<LibraryPublisherStatus> CheckAccessAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        return role is null
            ? LibraryPublisherStatus.NotFound
            : LibraryBookAccessPolicy.CanAdd(role.Value)
                ? LibraryPublisherStatus.Ok
                : LibraryPublisherStatus.Forbidden;
    }
}

internal sealed record LibraryPublisherResult(
    LibraryPublisherStatus Status,
    LibraryPublisherListResponse? List = null,
    RenameLibraryPublishersResponse? Renamed = null);

internal enum LibraryPublisherStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
}
