using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Categories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Imports;

internal sealed class LibraryBookImporter(
    LegivumDbContext database,
    ICatalogDraftWriter catalogDraftWriter,
    BookCategoryService categoryService,
    TimeProvider timeProvider) : ILibraryBookImporter
{
    // Archived copies count too: a book somebody gave away is still known.
    internal const string MatchSql = """
        WITH wanted AS MATERIALIZED (
            SELECT wanted.row, wanted.isbn13, wanted.isbn10, wanted.title,
                   btrim(split_part(wanted.title, ':', 1)) AS short_title
            FROM unnest(@rows, @isbn13, @isbn10, @titles) AS wanted(row, isbn13, isbn10, title)
        ),
        held AS MATERIALIZED (
            SELECT DISTINCT ON (binding.id)
                binding.id AS catalog_entry_id,
                edition.id AS edition_id,
                edition.scope_key,
                edition.work_id,
                edition.printed_title,
                edition.search_title,
                btrim(split_part(edition.search_title, ':', 1)) AS short_title,
                copy.id AS copy_id
            FROM libraries.copies copy
            JOIN catalog.library_editions binding
              ON binding.id = copy.catalog_entry_id AND binding.library_id = copy.library_id
            JOIN catalog.editions edition
              ON edition.id = binding.edition_id AND edition.scope_key = binding.edition_scope_key
            WHERE copy.library_id = @library_id
            ORDER BY binding.id, (copy.state = 'Active') DESC, copy.created_at DESC, copy.id
        ),
        found AS (
            SELECT wanted.row, held.*, TRUE AS same_isbn, 0 AS distance
            FROM held
            JOIN catalog.edition_identifiers identifier
              ON identifier.edition_id = held.edition_id AND identifier.scope_key = held.scope_key
            JOIN wanted ON identifier.value IN (wanted.isbn13, wanted.isbn10)
            UNION ALL
            SELECT wanted.row, held.*, FALSE,
                   CASE WHEN held.search_title = wanted.title THEN 1 ELSE 2 END
            FROM wanted
            JOIN held ON held.short_title = wanted.short_title
            WHERE held.search_title = wanted.title
               OR held.search_title = held.short_title
               OR wanted.title = wanted.short_title
        )
        SELECT found.row,
               found.same_isbn,
               library.name,
               found.copy_id,
               found.catalog_entry_id,
               found.printed_title,
               ARRAY(
                   SELECT author.credited_as
                   FROM catalog.work_contributions author
                   WHERE author.work_id = found.work_id AND author.scope_key = found.scope_key
                   ORDER BY author.position),
               (SELECT identifier.value
                FROM catalog.edition_identifiers identifier
                WHERE identifier.edition_id = found.edition_id AND identifier.scope_key = found.scope_key
                ORDER BY identifier.type DESC
                LIMIT 1)
        FROM found
        JOIN libraries.libraries library ON library.id = @library_id
        ORDER BY found.row, found.distance, found.copy_id;
        """;

    public async Task<BookImportAccess> AuthorizeAsync(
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
        return role is not LibraryRole known
            ? BookImportAccess.NotFound
            : LibraryBookAccessPolicy.CanAdd(known)
                ? BookImportAccess.Allowed
                : BookImportAccess.Forbidden;
    }

    public bool IsValid(
        Guid libraryId,
        AddBookRequest book,
        IReadOnlyCollection<string> categories)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(categories);
        try
        {
            ManualBookDraft.Create(libraryId, book);
            // A list knows nothing about this library's shelves, and its books are
            // added now.
            return book.LocationId is null && book.AddedAt is null && BookCategoryService.AreValid(categories);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public async Task LockAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Books must be imported in a transaction.");
        }
        string key = $"library-import:{libraryId:D}";
        _ = await database.Database.SqlQuery<int>(
                $"SELECT 1 AS \"Value\" FROM pg_advisory_xact_lock(hashtextextended({key}, 0))")
            .SingleAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, BookImportMatch>> MatchAsync(
        Guid accountId,
        Guid libraryId,
        IReadOnlyCollection<BookImportQuery> queries,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queries);
        Dictionary<string, BookImportMatch> matches =
            await FindImportedAsync(accountId, queries, cancellationToken);
        BookImportQuery[] open = [.. queries.Where(query => !matches.ContainsKey(query.Key))];
        if (open.Length > 0)
        {
            await FindSameAsync(libraryId, open, matches, cancellationToken);
        }
        return matches;
    }

    public async Task<ImportedBook> StageAsync(
        Guid accountId,
        Guid libraryId,
        BookImportQuery book,
        bool archived,
        IReadOnlyList<string> categories,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(book);
        var draft = ManualBookDraft.Create(libraryId, book.Book);
        CatalogDraftReference catalog = catalogDraftWriter.StageManualDraft(draft.CatalogDraft);
        DateTimeOffset now = timeProvider.GetUtcNow();
        Copy copy = Copy.Create(
            libraryId,
            catalog.CatalogEntryId,
            draft.CatalogDraft.Format,
            accountId,
            RequestId(libraryId, book.Key),
            draft.Fingerprint,
            draft.Medium,
            now,
            draft.HideFromPublic,
            locationId: null,
            draft.Details);
        if (archived)
        {
            copy.Archive(accountId, now);
        }
        database.Add(copy);
        if (categories.Count > 0 &&
            !await categoryService.StageForNewBookAsync(
                libraryId,
                catalog.CatalogEntryId.Value,
                categories,
                cancellationToken))
        {
            throw new TooManyCategoriesException();
        }
        return new ImportedBook(
            catalog.WorkId.Value,
            catalog.EditionId.Value,
            copy.Id,
            catalog.CatalogEntryId.Value,
            draft.CatalogDraft.Title,
            // Staged just now, in this transaction.
            [.. database.ChangeTracker.Entries<BookCategoryAssignment>()
                .Where(entry => entry.Entity.CatalogEntryId == catalog.CatalogEntryId.Value)
                .Select(entry => entry.Entity.CategoryId)],
            [.. database.ChangeTracker.Entries<BookCategory>()
                .Where(entry => entry.State == EntityState.Added)
                .Select(entry => entry.Entity.Id)]);
    }

    private static Guid RequestId(Guid libraryId, string key) =>
        DerivedId.From("imported-copy", libraryId, key);

    private async Task<Dictionary<string, BookImportMatch>> FindImportedAsync(
        Guid accountId,
        IReadOnlyCollection<BookImportQuery> queries,
        CancellationToken cancellationToken)
    {
        Guid[] libraryIds = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership => membership.AccountId == accountId)
            .Select(membership => membership.LibraryId)
            .ToArrayAsync(cancellationToken);
        Dictionary<Guid, string> keyByRequest = libraryIds
            .SelectMany(libraryId => queries.Select(query => (Id: RequestId(libraryId, query.Key), query.Key)))
            .ToDictionary(pair => pair.Id, pair => pair.Key);
        Guid[] requestIds = [.. keyByRequest.Keys];
        var copies = await (
            from copy in database.Set<Copy>().AsNoTracking()
            join library in database.Set<Library>().AsNoTracking() on copy.LibraryId equals library.Id
            where copy.CreatedByAccountId == accountId &&
                requestIds.Contains(copy.CreationRequestId) &&
                libraryIds.Contains(copy.LibraryId)
            select new { copy.CreationRequestId, copy.LibraryId, library.Name, copy.Id, copy.CatalogEntryId })
            .ToListAsync(cancellationToken);
        Dictionary<string, BookImportQuery> queryByKey = queries.ToDictionary(query => query.Key);
        var matches = new Dictionary<string, BookImportMatch>(StringComparer.Ordinal);
        foreach (var copy in copies)
        {
            string key = keyByRequest[copy.CreationRequestId];
            AddBookRequest book = queryByKey[key].Book;
            // The title of the list is enough to say which entry is meant.
            matches[key] = new BookImportMatch(
                BookImportMatchKind.Imported,
                copy.LibraryId,
                copy.Name,
                copy.Id,
                copy.CatalogEntryId,
                book.Title,
                book.Authors ?? [],
                book.Isbn);
        }
        return matches;
    }

    private async Task FindSameAsync(
        Guid libraryId,
        BookImportQuery[] queries,
        Dictionary<string, BookImportMatch> matches,
        CancellationToken cancellationToken)
    {
        (string? Isbn13, string? Isbn10)[] isbns = [.. queries.Select(query => BothForms(query.Book.Isbn))];
        bool wasClosed = database.Database.GetDbConnection().State == ConnectionState.Closed;
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                MatchSql,
                (NpgsqlConnection)database.Database.GetDbConnection());
            command.Parameters.Add(new NpgsqlParameter("library_id", NpgsqlDbType.Uuid) { Value = libraryId });
            AddArray(command, "rows", NpgsqlDbType.Integer, Enumerable.Range(0, queries.Length).ToArray());
            AddArray(command, "isbn13", NpgsqlDbType.Text, isbns.Select(isbn => isbn.Isbn13).ToArray());
            AddArray(command, "isbn10", NpgsqlDbType.Text, isbns.Select(isbn => isbn.Isbn10).ToArray());
            AddArray(command, "titles", NpgsqlDbType.Text,
                queries.Select(query => SearchKey.Fold(query.Book.Title.Trim())).ToArray());
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                BookImportQuery query = queries[reader.GetInt32(0)];
                bool sameIsbn = reader.GetBoolean(1);
                string[] authors = reader.GetFieldValue<string[]>(6);
                // The best match comes first.
                if (matches.ContainsKey(query.Key) ||
                    !sameIsbn && !MayShareAuthor(query.Book.Authors, authors))
                {
                    continue;
                }
                matches[query.Key] = new BookImportMatch(
                    sameIsbn ? BookImportMatchKind.SameIsbn : BookImportMatchKind.SameTitle,
                    libraryId,
                    reader.GetString(2),
                    reader.GetGuid(3),
                    reader.GetGuid(4),
                    reader.GetString(5),
                    authors,
                    await reader.IsDBNullAsync(7, cancellationToken) ? null : reader.GetString(7));
            }
        }
        finally
        {
            if (wasClosed)
            {
                await database.Database.CloseConnectionAsync();
            }
        }
    }

    // First names are written in many ways ("J. R. R.", "John Ronald"), so the
    // surname decides. Without an author on one side nothing speaks against it.
    internal static bool MayShareAuthor(
        IReadOnlyCollection<string>? left,
        IReadOnlyCollection<string>? right)
    {
        HashSet<string> surnames = [.. (left ?? []).Select(Surname)];
        return surnames.Count == 0 ||
            right is null or { Count: 0 } ||
            right.Any(author => surnames.Contains(Surname(author)));

        static string Surname(string name) =>
            SearchKey.Fold(name).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[^1];
    }

    // One book can be written with ten digits here and thirteen there.
    internal static (string? Isbn13, string? Isbn10) BothForms(string? isbn)
    {
        if (!CatalogIsbnValidator.TryCanonicalize(isbn ?? string.Empty, out string canonical))
        {
            return (null, null);
        }
        if (canonical.Length == 10)
        {
            string body = "978" + canonical[..9];
            int sum = body.Select((digit, index) => (digit - '0') * (index % 2 == 0 ? 1 : 3)).Sum();
            return (body + (char)('0' + (10 - sum % 10) % 10), canonical);
        }
        if (!canonical.StartsWith("978", StringComparison.Ordinal))
        {
            return (canonical, null);
        }
        string digits = canonical[3..12];
        int check = (11 - digits.Select((digit, index) => (digit - '0') * (10 - index)).Sum() % 11) % 11;
        return (canonical, digits + (check == 10 ? 'X' : (char)('0' + check)));
    }

    private static void AddArray(NpgsqlCommand command, string name, NpgsqlDbType type, Array values) =>
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Array | type) { Value = values });
}
