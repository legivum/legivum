using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Books;

// Authorization-aware read projection, following the Libraries search read
// model: Catalog still owns all binding entities, writes and domain behavior.
internal sealed class LibraryBookAccessReader(LegivumDbContext database) : ILibraryBookAccessReader
{
    private const string AccessSql = """
        SELECT membership.role AS "Value"
        FROM libraries.library_memberships membership
        JOIN catalog.library_editions binding
          ON binding.library_id = membership.library_id AND binding.id = @catalog_entry_id
        WHERE membership.library_id = @library_id AND membership.account_id = @account_id
        """;

    public async Task<LibraryBookAccess> ReadAsync(Guid accountId, Guid libraryId, Guid catalogEntryId,
        bool acquireWriteLease, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || libraryId == Guid.Empty || catalogEntryId == Guid.Empty)
            return LibraryBookAccess.NotFound;
        if (acquireWriteLease)
        {
            if (database.Database.CurrentTransaction is null)
                throw new InvalidOperationException("A book write lease requires a transaction.");
            await database.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'", cancellationToken);
        }
        string sql = acquireWriteLease ? AccessSql + " FOR SHARE OF membership" : AccessSql;
        string? role = await database.Database.SqlQueryRaw<string>(sql,
            new NpgsqlParameter("account_id", accountId),
            new NpgsqlParameter("library_id", libraryId),
            new NpgsqlParameter("catalog_entry_id", catalogEntryId)).SingleOrDefaultAsync(cancellationToken);
        return role switch
        {
            "Owner" or "Admin" or "Editor" => LibraryBookAccess.Edit,
            "Viewer" => LibraryBookAccess.Read,
            _ => LibraryBookAccess.NotFound,
        };
    }
}
