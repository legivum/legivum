using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Categories;

/// <summary>
/// How many books with a copy in use a category has: its own, and together with
/// those of the categories below it. A book in two of them counts once.
/// </summary>
internal static class CategoryBookCounts
{
    private const string Sql = """
        WITH RECURSIVE below AS (
            SELECT id AS root, id
            FROM libraries.categories
            WHERE library_id = ANY(@library_ids)
            UNION
            SELECT below.root, category.id
            FROM below
            JOIN libraries.categories category
              ON category.parent_id = below.id AND category.library_id = ANY(@library_ids)
        )
        SELECT below.root AS "CategoryId",
               (COUNT(DISTINCT assignment.catalog_entry_id) FILTER (WHERE below.root = below.id))::int AS "Own",
               COUNT(DISTINCT assignment.catalog_entry_id)::int AS "Total"
        FROM below
        JOIN libraries.book_categories assignment ON assignment.category_id = below.id
        WHERE EXISTS (
            SELECT 1
            FROM libraries.copies copy
            WHERE copy.library_id = assignment.library_id
              AND copy.catalog_entry_id = assignment.catalog_entry_id
              AND copy.state = 'Active')
        GROUP BY below.root
        """;

    // Categories without books are absent.
    internal static Task<Dictionary<Guid, CategoryBookCount>> ReadAsync(
        LegivumDbContext database,
        Guid[] libraryIds,
        CancellationToken cancellationToken) =>
        database.Database
            .SqlQueryRaw<CategoryBookCount>(Sql, new NpgsqlParameter("library_ids", libraryIds))
            .ToDictionaryAsync(count => count.CategoryId, cancellationToken);

    // Books with a copy in use that are in no category of their library.
    internal static Task<int> ReadWithoutAsync(
        LegivumDbContext database,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        database.Set<Copy>()
            .Where(copy => copy.LibraryId == libraryId &&
                copy.State == CopyState.Active &&
                !database.Set<BookCategoryAssignment>().Any(assignment =>
                    assignment.LibraryId == libraryId &&
                    assignment.CatalogEntryId == copy.CatalogEntryId))
            .Select(copy => copy.CatalogEntryId)
            .Distinct()
            .CountAsync(cancellationToken);
}

internal sealed record CategoryBookCount(Guid CategoryId, int Own, int Total);
