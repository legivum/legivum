using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Search;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class ListLibraryBooksService(
    LegivumDbContext database,
    ICatalogBookProjectionReader catalogReader,
    ILibraryBookLookReader bookLooks)
{
    internal async Task<ListLibraryBooksResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        int limit,
        BookCursor? cursor,
        BookListState state,
        Guid? categoryId,
        bool withoutCategory,
        CancellationToken cancellationToken)
    {
        CopyState copyState = state == BookListState.Archived
            ? CopyState.Archived
            : CopyState.Active;
        IQueryable<Copy> copies = database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && copy.State == copyState);
        if (categoryId is not null)
        {
            Guid[] categoryIds = await ReadWithDescendantsAsync(libraryId, categoryId.Value, cancellationToken);
            copies = copies.Where(copy => database.Set<BookCategoryAssignment>().Any(assignment =>
                assignment.LibraryId == libraryId &&
                categoryIds.Contains(assignment.CategoryId) &&
                assignment.CatalogEntryId == copy.CatalogEntryId));
        }
        if (withoutCategory)
        {
            copies = copies.Where(copy => !database.Set<BookCategoryAssignment>().Any(assignment =>
                assignment.LibraryId == libraryId &&
                assignment.CatalogEntryId == copy.CatalogEntryId));
        }
        if (cursor is { } position)
        {
            copies = copies.Where(copy =>
                copy.CreatedAt < position.CreatedAt ||
                (copy.CreatedAt == position.CreatedAt &&
                 copy.Id.CompareTo(position.CopyId) < 0));
        }

        IQueryable<LibraryMembership> membership = database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == libraryId &&
                membership.AccountId == accountId);
        MembershipBookPage? page = await membership
            .Select(membership => new MembershipBookPage(
                membership.Role,
                copies
                    .OrderByDescending(copy => copy.CreatedAt)
                    .ThenByDescending(copy => copy.Id)
                    .Select(copy => new BookCopyPageRow(
                        copy.Id,
                        copy.CatalogEntryId,
                        copy.Medium,
                        copy.State,
                        copy.HideFromPublic,
                        copy.Revision,
                        copy.CreatedAt))
                    .Take(limit + 1)
                    .ToArray()))
            .SingleOrDefaultAsync(cancellationToken);

        if (page is null)
        {
            return ListLibraryBooksResult.NotFound;
        }
        if (!LibraryBookAccessPolicy.CanList(page.Role))
        {
            return ListLibraryBooksResult.Forbidden;
        }

        List<BookCopyPageRow> rows = [.. page.Rows];
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }
        string? nextCursor = hasMore
            ? BookCursorCodec.Encode(new BookCursor(
                rows[^1].CreatedAt,
                rows[^1].CopyId))
            : null;
        return ListLibraryBooksResult.Found(
            await ToResponseAsync(libraryId, page.Role, rows, nextCursor, cancellationToken));
    }

    // The books of a category are also those of the categories below it.
    private async Task<Guid[]> ReadWithDescendantsAsync(
        Guid libraryId,
        Guid categoryId,
        CancellationToken cancellationToken) =>
        [
            .. new CategoryTree(await database.Set<BookCategory>()
                .AsNoTracking()
                .Where(category => category.LibraryId == libraryId)
                .ToListAsync(cancellationToken))
                .WithDescendants(categoryId),
        ];

    /// <summary>
    /// One page in another order than newest first. The position is the last
    /// copy shown: its keys are read again, so the cursor stays small and works
    /// for every order.
    /// </summary>
    internal async Task<ListLibraryBooksResult> ListSortedAsync(
        Guid accountId,
        Guid libraryId,
        int limit,
        Guid? afterCopyId,
        BookListState state,
        Guid? categoryId,
        bool withoutCategory,
        BookListSort sort,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == libraryId &&
                membership.AccountId == accountId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return ListLibraryBooksResult.NotFound;
        }
        if (!LibraryBookAccessPolicy.CanList(role.Value))
        {
            return ListLibraryBooksResult.Forbidden;
        }

        CopyState copyState = state == BookListState.Archived
            ? CopyState.Archived
            : CopyState.Active;
        List<Guid> order = await database.Database
            .SqlQueryRaw<Guid>(
                LibraryBookOrder.Sql(sort),
                new NpgsqlParameter("library_id", libraryId),
                new NpgsqlParameter("state", copyState.ToString()),
                new NpgsqlParameter("after", NpgsqlDbType.Uuid)
                {
                    Value = (object?)afterCopyId ?? DBNull.Value,
                },
                new NpgsqlParameter("category_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                {
                    Value = categoryId is Guid category
                        ? await ReadWithDescendantsAsync(libraryId, category, cancellationToken)
                        : DBNull.Value,
                },
                new NpgsqlParameter("without_category", withoutCategory),
                new NpgsqlParameter("take", limit + 1))
            .ToListAsync(cancellationToken);
        bool hasMore = order.Count > limit;
        if (hasMore)
        {
            order.RemoveAt(limit);
        }
        Dictionary<Guid, BookCopyPageRow> found = await database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && order.Contains(copy.Id))
            .Select(copy => new BookCopyPageRow(
                copy.Id,
                copy.CatalogEntryId,
                copy.Medium,
                copy.State,
                copy.HideFromPublic,
                copy.Revision,
                copy.CreatedAt))
            .ToDictionaryAsync(row => row.CopyId, cancellationToken);
        List<BookCopyPageRow> rows = [.. order.Where(found.ContainsKey).Select(id => found[id])];
        string? nextCursor = hasMore
            ? TitleCursorTokenCodec.Encode(sort.ToString(), order[^1])
            : null;
        return ListLibraryBooksResult.Found(
            await ToResponseAsync(libraryId, role.Value, rows, nextCursor, cancellationToken));
    }

    private async Task<BookListResponse> ToResponseAsync(
        Guid libraryId,
        LibraryRole role,
        List<BookCopyPageRow> rows,
        string? nextCursor,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, CatalogBookProjection> projections =
            await ReadCatalogAsync(rows, cancellationToken);
        IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks = await bookLooks.ReadAsync(
            [.. rows.Select(row => new LibraryBookKey(libraryId, row.CatalogEntryId)).Distinct()],
            cancellationToken);
        BookListItemResponse[] items =
        [
            .. rows.Select(row =>
            {
                if (!projections.TryGetValue(row.CatalogEntryId, out CatalogBookProjection? catalog))
                {
                    throw new InvalidOperationException(
                        "A catalog projection is missing for a library copy.");
                }
                LibraryBookLook? look = looks.GetValueOrDefault(new LibraryBookKey(libraryId, row.CatalogEntryId));
                return new BookListItemResponse(
                    row.CopyId,
                    row.CatalogEntryId,
                    catalog.WorkId.Value,
                    catalog.PrintedTitle,
                    catalog.Subtitle,
                    catalog.Isbn,
                    catalog.Format.ToString(),
                    row.Medium.ToString(),
                    catalog.Scope.ToString(),
                    catalog.SharedEditionId?.Value,
                    catalog.Authors,
                    catalog.Translators,
                    row.State.ToString(),
                    row.HideFromPublic,
                    LibraryBookAccessPolicy.CanAdd(role),
                    row.Revision,
                    row.CreatedAt,
                    catalog.PageCount,
                    catalog.DurationSeconds,
                    look?.CoverDesign,
                    catalog.PublicationYear,
                    look?.SpineAspect,
                    look?.HasCover ?? false,
                    look?.Revision,
                    catalog.HeightMillimetres);
            }),
        ];
        return new BookListResponse(items, nextCursor);
    }

    private async Task<IReadOnlyDictionary<Guid, CatalogBookProjection>> ReadCatalogAsync(
        List<BookCopyPageRow> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, CatalogBookProjection>();
        }

        CatalogLibraryEditionId[] entryIds =
        [
            .. rows.Select(row => new CatalogLibraryEditionId(row.CatalogEntryId))
                .Distinct(),
        ];
        IReadOnlyList<CatalogBookProjection> projections = await catalogReader.ReadAsync(
            new CatalogProjectionQuery(entryIds),
            cancellationToken);
        return projections.ToDictionary(
            projection => projection.CatalogEntryId.Value);
    }
}

internal sealed record ListLibraryBooksResult(
    ListLibraryBooksStatus Status,
    BookListResponse? Response)
{
    internal static ListLibraryBooksResult NotFound { get; } =
        new(ListLibraryBooksStatus.NotFound, null);

    internal static ListLibraryBooksResult Forbidden { get; } =
        new(ListLibraryBooksStatus.Forbidden, null);

    internal static ListLibraryBooksResult Found(BookListResponse response) =>
        new(ListLibraryBooksStatus.Found, response);
}

internal enum ListLibraryBooksStatus
{
    Found,
    NotFound,
    Forbidden,
}

internal enum BookListState
{
    Active,
    Archived,
}

internal enum BookListSort
{
    Newest,
    Title,
    Author,
    Publisher,
    Year,
    Series,
}

/// <summary>
/// The copies of one library in a reader's order, as SQL. Every order ends with
/// the folded title and the copy, so that it is complete.
/// </summary>
internal static class LibraryBookOrder
{
    // A leading 0 or 1 puts books without the value last.
    private const string AuthorKey = """
        COALESCE((
            SELECT '0' || regexp_replace(author.search_credited_as, '^.*\s', '') ||
                   ' ' || author.search_credited_as
            FROM catalog.work_contributions author
            WHERE author.work_id = edition.work_id AND author.scope_key = edition.scope_key
            ORDER BY author.position
            LIMIT 1), '1')
        """;

    private const string YearKey =
        "COALESCE('0' || lpad((9999 - edition.publication_year)::text, 4, '0'), '1')";

    private const string Template = """
        WITH keyed AS (
            SELECT copy.id, copy.state, __KEY__ AS key, COALESCE(edition.search_title, '') AS title
            FROM libraries.copies copy
            JOIN catalog.library_editions binding
              ON binding.id = copy.catalog_entry_id AND binding.library_id = copy.library_id
            JOIN catalog.editions edition
              ON edition.id = binding.edition_id AND edition.scope_key = binding.edition_scope_key
            WHERE copy.library_id = @library_id
              AND (@category_ids IS NULL OR EXISTS (
                  SELECT 1
                  FROM libraries.book_categories assignment
                  WHERE assignment.library_id = copy.library_id
                    AND assignment.catalog_entry_id = copy.catalog_entry_id
                    AND assignment.category_id = ANY(@category_ids)))
              AND (NOT @without_category OR NOT EXISTS (
                  SELECT 1
                  FROM libraries.book_categories assignment
                  WHERE assignment.library_id = copy.library_id
                    AND assignment.catalog_entry_id = copy.catalog_entry_id))
        )
        SELECT id AS "Value"
        FROM keyed
        WHERE state = @state
          AND (@after IS NULL OR
               (key, title, id) > (SELECT last.key, last.title, last.id FROM keyed last WHERE last.id = @after))
        ORDER BY key, title, id
        LIMIT @take
        """;

    private static readonly string PublisherKey =
        $"COALESCE('0' || {SearchKey.Sql("edition.publisher")}, '1')";

    // A series stands together in the order of its numbers: 2 before 10, and
    // books without a number after them.
    private static readonly string SeriesKey =
        $"COALESCE('0' || {SearchKey.Sql("edition.series_title")} || ' ' || " +
        "lpad(COALESCE(left(substring(edition.series_number FROM '[0-9]+'), 9), '999999999'), 9, '0') || " +
        "' ' || COALESCE(edition.series_number, ''), '1')";

    // Authors sort by surname, taken to be the last word of the name.
    internal static string Sql(BookListSort sort) => Template.Replace(
        "__KEY__",
        sort switch
        {
            BookListSort.Title => "''",
            BookListSort.Author => AuthorKey,
            BookListSort.Publisher => PublisherKey,
            BookListSort.Year => YearKey,
            BookListSort.Series => SeriesKey,
            _ => throw new ArgumentOutOfRangeException(nameof(sort)),
        },
        StringComparison.Ordinal);
}

internal sealed record BookCopyPageRow(
    Guid CopyId,
    Guid CatalogEntryId,
    CopyMedium Medium,
    CopyState State,
    bool HideFromPublic,
    long Revision,
    DateTimeOffset CreatedAt);

internal sealed record MembershipBookPage(
    LibraryRole Role,
    BookCopyPageRow[] Rows);
