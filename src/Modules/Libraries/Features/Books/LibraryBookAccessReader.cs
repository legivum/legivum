using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class LibraryBookAccessReader(
    LegivumDbContext database,
    ICatalogBindingReader bindings) : ILibraryBookAccessReader
{
    public async Task<LibraryBookAccess> ReadAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        bool acquireWriteLease,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || libraryId == Guid.Empty || catalogEntryId == Guid.Empty)
        {
            return LibraryBookAccess.NotFound;
        }
        IQueryable<LibraryMembership> memberships;
        if (acquireWriteLease)
        {
            if (database.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("A book write lease requires a transaction.");
            }
            // Bound a contended membership lease too; do not hold a media barrier
            // indefinitely while member management owns this row.
            await database.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'", cancellationToken);
            memberships = database.Set<LibraryMembership>().FromSqlInterpolated($"""
                SELECT * FROM libraries.library_memberships
                WHERE library_id = {libraryId} AND account_id = {accountId}
                FOR SHARE
                """);
        }
        else
        {
            memberships = database.Set<LibraryMembership>()
                .Where(membership => membership.LibraryId == libraryId && membership.AccountId == accountId);
        }
        LibraryMembership? membership = await memberships.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (membership is null || !LibraryBookAccessPolicy.CanList(membership.Role) ||
            !await bindings.ExistsAsync(libraryId, catalogEntryId, cancellationToken))
        {
            return LibraryBookAccess.NotFound;
        }
        return LibraryBookAccessPolicy.CanAdd(membership.Role) ? LibraryBookAccess.Edit : LibraryBookAccess.Read;
    }
}
