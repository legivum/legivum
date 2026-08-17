using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class LibraryReadingAccessReader(LegivumDbContext database)
    : ILibraryReadingAccessReader
{
    public Task<bool> CanAccessAsync(
        LibraryReadingAccessQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AccountId == Guid.Empty ||
            query.LibraryId == Guid.Empty ||
            query.CatalogEntryId == Guid.Empty ||
            query.CopyId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        IQueryable<LibraryMembership> memberships = database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == query.AccountId &&
                membership.LibraryId == query.LibraryId);
        if (query.CopyId is null)
        {
            return memberships.AnyAsync(cancellationToken);
        }

        return (
            from membership in memberships
            join copy in database.Set<Copy>().AsNoTracking()
                on membership.LibraryId equals copy.LibraryId
            where copy.Id == query.CopyId &&
                  copy.CatalogEntryId == query.CatalogEntryId
            select copy.Id)
            .AnyAsync(cancellationToken);
    }
}
