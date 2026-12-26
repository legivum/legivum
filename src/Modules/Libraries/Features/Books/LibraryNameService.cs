using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

// Catalogues spell one publisher or author in many ways. Members who may edit
// books see the spellings of their library and can give several of them one name.
internal sealed class LibraryNameService(
    LegivumDbContext database,
    ICatalogNameStore names)
{
    internal const int MaximumListed = 1_000;
    internal const int MaximumRenamed = 50;

    internal async Task<LibraryNameResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        CatalogNameKind kind,
        CancellationToken cancellationToken)
    {
        LibraryNameStatus access = await CheckAccessAsync(accountId, libraryId, cancellationToken);
        if (access != LibraryNameStatus.Ok)
        {
            return new(access);
        }
        IReadOnlyList<CatalogName> listed = await names.ListAsync(
            libraryId,
            kind,
            MaximumListed,
            cancellationToken);
        return new(
            LibraryNameStatus.Ok,
            List: new LibraryNameListResponse(
                [.. listed.Select(name => new LibraryNameResponse(name.Name, name.BookCount))]));
    }

    internal async Task<LibraryNameResult> RenameAsync(
        Guid accountId,
        Guid libraryId,
        CatalogNameKind kind,
        RenameLibraryNamesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        LibraryNameStatus access = await CheckAccessAsync(accountId, libraryId, cancellationToken);
        if (access != LibraryNameStatus.Ok)
        {
            return new(access);
        }
        if (request.Names is null or { Count: 0 or > MaximumRenamed } ||
            request.Names.Any(string.IsNullOrWhiteSpace) ||
            string.IsNullOrWhiteSpace(request.NewName))
        {
            return new(LibraryNameStatus.Invalid);
        }
        try
        {
            int changed = await names.RenameAsync(
                libraryId,
                kind,
                request.Names,
                request.NewName,
                cancellationToken);
            return new(LibraryNameStatus.Ok, Renamed: new RenameLibraryNamesResponse(changed));
        }
        catch (ArgumentException)
        {
            return new(LibraryNameStatus.Invalid);
        }
    }

    private async Task<LibraryNameStatus> CheckAccessAsync(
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
            ? LibraryNameStatus.NotFound
            : LibraryBookAccessPolicy.CanAdd(role.Value)
                ? LibraryNameStatus.Ok
                : LibraryNameStatus.Forbidden;
    }
}

internal sealed record LibraryNameResult(
    LibraryNameStatus Status,
    LibraryNameListResponse? List = null,
    RenameLibraryNamesResponse? Renamed = null);

internal enum LibraryNameStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
}
