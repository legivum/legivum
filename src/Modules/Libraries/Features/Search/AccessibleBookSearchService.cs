using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Listing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Search;

internal sealed class AccessibleBookSearchService(
    LegivumDbContext database,
    ILibraryBookLookReader bookLooks)
{
    // The first word finds the candidates through the trigram indexes; the other
    // words are then looked up on those candidates only. Each word may stand in
    // a different place: "kemal memed" is an author and a title.
    private const string MatchingEditionsSql = """
        WITH matching_keys AS MATERIALIZED (
            SELECT edition.id, edition.scope_key
            FROM catalog.editions edition
            WHERE @isbn IS NULL
              AND edition.search_title LIKE @pattern ESCAPE E'\\'
            UNION
            SELECT edition.id, edition.scope_key
            FROM catalog.work_titles title
            JOIN catalog.editions edition
              ON edition.work_id = title.work_id AND edition.scope_key = title.scope_key
            WHERE @isbn IS NULL
              AND title.search_value LIKE @pattern ESCAPE E'\\'
            UNION
            SELECT edition.id, edition.scope_key
            FROM catalog.work_contributions author
            JOIN catalog.editions edition
              ON edition.work_id = author.work_id AND edition.scope_key = author.scope_key
            WHERE @isbn IS NULL
              AND author.search_credited_as LIKE @pattern ESCAPE E'\\'
            UNION
            SELECT edition.id, edition.scope_key
            FROM catalog.edition_contributions translator
            JOIN catalog.editions edition
              ON edition.id = translator.edition_id AND edition.scope_key = translator.scope_key
            WHERE @isbn IS NULL
              AND translator.search_credited_as LIKE @pattern ESCAPE E'\\'
            UNION
            SELECT edition.id, edition.scope_key
            FROM catalog.edition_identifiers identifier
            JOIN catalog.editions edition
              ON edition.id = identifier.edition_id AND edition.scope_key = identifier.scope_key
            WHERE @isbn IS NOT NULL AND identifier.value = @isbn
        ),
        matching_editions AS MATERIALIZED (
            SELECT edition.*
            FROM catalog.editions edition
            JOIN matching_keys key
              ON key.id = edition.id AND key.scope_key = edition.scope_key
            WHERE NOT EXISTS (
                SELECT 1
                FROM unnest(@other_patterns) AS other(pattern)
                WHERE edition.search_title NOT LIKE other.pattern ESCAPE E'\\'
                  AND NOT EXISTS (
                    SELECT 1
                    FROM catalog.work_titles title
                    WHERE title.work_id = edition.work_id AND title.scope_key = edition.scope_key
                      AND title.search_value LIKE other.pattern ESCAPE E'\\')
                  AND NOT EXISTS (
                    SELECT 1
                    FROM catalog.work_contributions author
                    WHERE author.work_id = edition.work_id AND author.scope_key = edition.scope_key
                      AND author.search_credited_as LIKE other.pattern ESCAPE E'\\')
                  AND NOT EXISTS (
                    SELECT 1
                    FROM catalog.edition_contributions translator
                    WHERE translator.edition_id = edition.id
                      AND translator.scope_key = edition.scope_key
                      AND translator.search_credited_as LIKE other.pattern ESCAPE E'\\'))
        )
        """;

    // __EDITIONS__ is the edition source: the matches for a query, or every
    // edition when browsing. Authorization comes from the membership join.
    private const string ResultSql = """
        __SELECT__
        FROM libraries.copies c
        JOIN libraries.library_memberships membership
          ON membership.library_id = c.library_id
         AND membership.account_id = @account_id
        JOIN libraries.libraries l ON l.id = c.library_id
        LEFT JOIN libraries.locations location
          ON location.id = c.location_id AND location.library_id = c.library_id
        JOIN catalog.library_editions binding
          ON binding.id = c.catalog_entry_id AND binding.library_id = c.library_id
        JOIN __EDITIONS__ e
          ON e.id = binding.edition_id AND e.scope_key = binding.edition_scope_key
        LEFT JOIN catalog.edition_promotions ep ON ep.shared_edition_id = e.id
        LEFT JOIN LATERAL (
            SELECT edition_identifier.value
            FROM catalog.edition_identifiers edition_identifier
            WHERE edition_identifier.edition_id = e.id
              AND edition_identifier.scope_key = e.scope_key
            ORDER BY (edition_identifier.type = 'Isbn13') DESC, edition_identifier.value
            LIMIT 1) identifier ON TRUE
        LEFT JOIN reading.readings reading
          ON reading.account_id = @account_id
         AND reading.work_id = COALESCE(ep.local_work_id, e.work_id)
        LEFT JOIN LATERAL (
            SELECT attempt.status
            FROM reading.attempts attempt
            WHERE attempt.reading_id = reading.id AND attempt.trashed_at IS NULL
            ORDER BY attempt.created_at DESC, attempt.id DESC
            LIMIT 1) latest_attempt ON TRUE
        WHERE c.state = @copy_state
          AND (@library_id IS NULL OR c.library_id = @library_id)
          AND (@location_id IS NULL OR c.location_id = @location_id)
          AND (@reading_statuses IS NULL OR
               COALESCE(latest_attempt.status, 'NotStarted') = ANY(@reading_statuses))
          AND (@category_key IS NULL OR EXISTS (
              SELECT 1
              FROM libraries.book_categories assignment
              WHERE assignment.catalog_entry_id = c.catalog_entry_id
                AND assignment.library_id = c.library_id
                AND assignment.category_id IN (
                    WITH RECURSIVE below AS (
                        SELECT id FROM libraries.categories WHERE search_name = @category_key
                        UNION
                        SELECT child.id
                        FROM libraries.categories child
                        JOIN below ON child.parent_id = below.id)
                    SELECT id FROM below)))
          AND (NOT @without_category OR NOT EXISTS (
              SELECT 1
              FROM libraries.book_categories assignment
              WHERE assignment.catalog_entry_id = c.catalog_entry_id
                AND assignment.library_id = c.library_id))
          __CURSOR__
        __ORDER__
        """;

    private const string RowSelectSql = """
        SELECT
            c.id,
            c.catalog_entry_id,
            e.id,
            COALESCE(ep.local_work_id, e.work_id) AS reading_work_id,
            e.printed_title,
            e.subtitle,
            identifier.value,
            e.format,
            c.medium,
            c.state,
            c.hide_from_public,
            l.id,
            l.name,
            location.id,
            location.name,
            ARRAY(
                SELECT wc.credited_as
                FROM catalog.work_contributions wc
                WHERE wc.work_id = e.work_id AND wc.scope_key = e.scope_key
                ORDER BY wc.position),
            ARRAY(
                SELECT ec.credited_as
                FROM catalog.edition_contributions ec
                WHERE ec.edition_id = e.id AND ec.scope_key = e.scope_key
                ORDER BY ec.position),
            reading.id,
            latest_attempt.status,
            EXISTS (
                SELECT 1
                FROM reading.attempts completed_attempt
                WHERE completed_attempt.reading_id = reading.id
                  AND completed_attempt.trashed_at IS NULL
                  AND completed_attempt.status = 'Completed'),
            c.created_at,
            e.search_title
        """;

    private const string NewestCursorSql = """
        AND (@cursor_at IS NULL OR
               c.created_at < @cursor_at OR
               (c.created_at = @cursor_at AND c.id < @cursor_id))
        """;

    private const string NewestOrderSql = """
        ORDER BY c.created_at DESC, c.id DESC
        LIMIT @take;
        """;

    // Title order walks the folded title, so "Çalıkuşu" sorts with "Cali…".
    private const string TitleCursorSql = """
        AND (@cursor_title IS NULL OR
               e.search_title > @cursor_title OR
               (e.search_title = @cursor_title AND c.id > @cursor_id))
        """;

    private const string TitleOrderSql = """
        ORDER BY e.search_title, c.id
        LIMIT @take;
        """;

    internal static readonly string SearchSql = Compose(browse: false, BookSearchSort.Newest, count: false);
    internal static readonly string BrowseSql = Compose(browse: true, BookSearchSort.Newest, count: false);
    internal static readonly string SearchByTitleSql = Compose(browse: false, BookSearchSort.Title, count: false);
    internal static readonly string BrowseByTitleSql = Compose(browse: true, BookSearchSort.Title, count: false);
    internal static readonly string CountSearchSql = Compose(browse: false, BookSearchSort.Newest, count: true);
    internal static readonly string CountBrowseSql = Compose(browse: true, BookSearchSort.Newest, count: true);

    // Every variant shares the authorization joins and filters; only the
    // edition source, the select list, the keyset and the order differ.
    private static string Compose(bool browse, BookSearchSort sort, bool count)
    {
        string sql = ResultSql
            .Replace("__EDITIONS__", browse ? "catalog.editions" : "matching_editions", StringComparison.Ordinal)
            .Replace("__SELECT__", count ? "SELECT count(*)" : RowSelectSql, StringComparison.Ordinal)
            .Replace(
                "__CURSOR__",
                count ? string.Empty : sort == BookSearchSort.Title ? TitleCursorSql : NewestCursorSql,
                StringComparison.Ordinal)
            .Replace(
                "__ORDER__",
                count ? ";" : sort == BookSearchSort.Title ? TitleOrderSql : NewestOrderSql,
                StringComparison.Ordinal);
        return browse ? sql : MatchingEditionsSql + "\n" + sql;
    }

    private static string RowsSql(BookSearchQuery query) => (query.IsBrowse, query.Sort) switch
    {
        (true, BookSearchSort.Title) => BrowseByTitleSql,
        (true, _) => BrowseSql,
        (false, BookSearchSort.Title) => SearchByTitleSql,
        (false, _) => SearchSql,
    };

    internal async Task<BookSearchResponse> SearchAsync(
        Guid accountId,
        BookSearchQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Search account is invalid.", nameof(accountId));
        }

        bool wasClosed = database.Database.GetDbConnection().State == ConnectionState.Closed;
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = (NpgsqlConnection)database.Database.GetDbConnection();
            await using var command = new NpgsqlCommand(RowsSql(query), connection);
            AddFilters(command, accountId, query);
            Add(command, "cursor_at", query.Cursor?.CreatedAt, NpgsqlDbType.TimestampTz);
            Add(command, "cursor_title", query.Cursor?.TitleKey, NpgsqlDbType.Text);
            Add(command, "cursor_id", query.Cursor?.CopyId, NpgsqlDbType.Uuid);
            Add(command, "take", query.Limit + 1, NpgsqlDbType.Integer);

            var rows = new List<BookSearchItemResponse>(query.Limit + 1);
            var titleKeys = new List<string>(query.Limit + 1);
            await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    rows.Add(new BookSearchItemResponse(
                        reader.GetGuid(0),
                        reader.GetGuid(1),
                        reader.GetGuid(2),
                        reader.GetGuid(3),
                        reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5),
                        reader.IsDBNull(6) ? null : reader.GetString(6),
                        reader.GetString(7),
                        reader.GetString(8),
                        reader.GetString(9),
                        reader.GetBoolean(10),
                        reader.GetGuid(11),
                        reader.GetString(12),
                        reader.IsDBNull(13) ? null : reader.GetGuid(13),
                        reader.IsDBNull(14) ? null : reader.GetString(14),
                        reader.GetFieldValue<string[]>(15),
                        reader.GetFieldValue<string[]>(16),
                        reader.IsDBNull(17) ? null : reader.GetGuid(17),
                        reader.IsDBNull(18) ? null : reader.GetString(18),
                        reader.GetBoolean(19),
                        reader.GetFieldValue<DateTimeOffset>(20)));
                    titleKeys.Add(reader.IsDBNull(21) ? string.Empty : reader.GetString(21));
                }
            }

            bool hasMore = rows.Count > query.Limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }
            IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks = await bookLooks.ReadAsync(
                [.. rows.Select(row => new LibraryBookKey(row.LibraryId, row.CatalogEntryId)).Distinct()],
                cancellationToken);
            for (int index = 0; index < rows.Count; index++)
            {
                if (looks.TryGetValue(
                        new LibraryBookKey(rows[index].LibraryId, rows[index].CatalogEntryId),
                        out LibraryBookLook? look))
                {
                    rows[index] = rows[index] with { CoverDesign = look.CoverDesign };
                }
            }
            string? nextCursor = !hasMore || rows.Count == 0
                ? null
                : query.Sort == BookSearchSort.Title
                    ? TitleCursorTokenCodec.Encode(titleKeys[rows.Count - 1], rows[^1].CopyId)
                    : DescendingCursorTokenCodec.Encode(rows[^1].CreatedAt, rows[^1].CopyId);

            // The total is counted once, for the first page; later pages keep it.
            int? totalCount = null;
            if (query.Cursor is null)
            {
                await using var count = new NpgsqlCommand(
                    query.IsBrowse ? CountBrowseSql : CountSearchSql,
                    connection);
                AddFilters(count, accountId, query);
                totalCount = Convert.ToInt32(
                    await count.ExecuteScalarAsync(cancellationToken),
                    System.Globalization.CultureInfo.InvariantCulture);
            }
            return new BookSearchResponse(rows, nextCursor, totalCount);
        }
        finally
        {
            if (wasClosed)
            {
                await database.Database.CloseConnectionAsync();
            }
        }
    }

    private static void AddFilters(NpgsqlCommand command, Guid accountId, BookSearchQuery query)
    {
        Add(command, "account_id", accountId, NpgsqlDbType.Uuid);
        Add(command, "copy_state", query.State.ToString(), NpgsqlDbType.Text);
        Add(command, "library_id", query.LibraryId, NpgsqlDbType.Uuid);
        Add(command, "location_id", query.LocationId, NpgsqlDbType.Uuid);
        Add(
            command,
            "reading_statuses",
            query.ReadingStatuses?.Select(status => status.ToString()).ToArray(),
            NpgsqlDbType.Array | NpgsqlDbType.Text);
        Add(command, "category_key", query.CategoryKey, NpgsqlDbType.Text);
        Add(command, "without_category", query.WithoutCategory, NpgsqlDbType.Boolean);
        Add(command, "isbn", query.Isbn, NpgsqlDbType.Text);
        Add(command, "pattern", query.Pattern, NpgsqlDbType.Text);
        Add(command, "other_patterns", query.OtherPatterns, NpgsqlDbType.Array | NpgsqlDbType.Text);
    }

    private static void Add(
        NpgsqlCommand command,
        string name,
        object? value,
        NpgsqlDbType type) =>
        command.Parameters.Add(new NpgsqlParameter(name, type)
        {
            Value = value ?? DBNull.Value,
        });
}
