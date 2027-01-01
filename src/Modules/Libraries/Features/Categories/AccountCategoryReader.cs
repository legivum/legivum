using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Categories;

internal sealed class AccountCategoryReader(LegivumDbContext database) : IAccountCategoryReader
{
    public async Task<IReadOnlyDictionary<LibraryBookKey, IReadOnlyList<string>>> ReadForBooksAsync(
        Guid accountId,
        IReadOnlyCollection<LibraryBookKey> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        // An entry belongs to one library, so its ID alone finds the book.
        Guid[] entries = [.. books.Select(book => book.CatalogEntryId).Distinct()];
        if (entries.Length == 0)
        {
            return new Dictionary<LibraryBookKey, IReadOnlyList<string>>();
        }
        var rows = await (
            from assignment in database.Set<BookCategoryAssignment>().AsNoTracking()
            join category in database.Set<BookCategory>().AsNoTracking()
                on assignment.CategoryId equals category.Id
            join membership in database.Set<LibraryMembership>().AsNoTracking()
                on assignment.LibraryId equals membership.LibraryId
            where membership.AccountId == accountId && entries.Contains(assignment.CatalogEntryId)
            orderby EF.Property<string>(category, BookCategoryConfiguration.SearchName)
            select new { assignment.LibraryId, assignment.CatalogEntryId, category.Name })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => new LibraryBookKey(row.LibraryId, row.CatalogEntryId))
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)[.. group.Select(row => row.Name)]);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<LibraryCategoryResponse>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        List<BookCategory> categories = await (
            from category in database.Set<BookCategory>().AsNoTracking()
            join membership in database.Set<LibraryMembership>().AsNoTracking()
                on category.LibraryId equals membership.LibraryId
            where membership.AccountId == accountId
            orderby EF.Property<string>(category, BookCategoryConfiguration.SearchName)
            select category)
            .ToListAsync(cancellationToken);
        Dictionary<Guid, CategoryBookCount> counts = await CategoryBookCounts.ReadAsync(
            database,
            [.. categories.Select(category => category.LibraryId).Distinct()],
            cancellationToken);
        return categories
            .GroupBy(category => category.LibraryId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<LibraryCategoryResponse>)
                [
                    .. group.Select(category =>
                        BookCategoryService.Describe(category, counts.GetValueOrDefault(category.Id))),
                ]);
    }

    public async Task<IReadOnlySet<Guid>> ListEditableLibrariesAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        (await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership => membership.AccountId == accountId)
            .Select(membership => new { membership.LibraryId, membership.Role })
            .ToListAsync(cancellationToken))
            .Where(membership => LibraryBookAccessPolicy.CanAdd(membership.Role))
            .Select(membership => membership.LibraryId)
            .ToHashSet();
}
