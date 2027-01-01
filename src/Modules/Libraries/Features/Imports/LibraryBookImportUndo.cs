using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Categories;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Imports;

internal sealed class LibraryBookImportUndo(
    LegivumDbContext database,
    ILibraryBookImporter importer,
    BookCategoryService categoryService,
    ICatalogDraftRemover catalog,
    ILibraryBookCoverUse covers) : ILibraryBookImportUndo
{
    public async Task LockAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        // In the order of an import.
        await importer.LockAsync(libraryId, cancellationToken);
        await categoryService.LockAsync(libraryId, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, AddedBookUse>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<AddedLibraryBook> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        Guid[] entryIds = [.. books.Select(book => book.CatalogEntryId)];
        // Archiving at the import carries the time of the import, so the two
        // times differ only after a later change.
        ILookup<Guid, CopyState> copies = (await database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && entryIds.Contains(copy.CatalogEntryId))
            .Select(copy => new CopyState(copy.Id, copy.CatalogEntryId, copy.UpdatedAt != copy.CreatedAt))
            .ToListAsync(cancellationToken))
            .ToLookup(copy => copy.CatalogEntryId);
        ILookup<Guid, Guid> categories = (await database.Set<BookCategoryAssignment>()
            .AsNoTracking()
            .Where(assignment =>
                assignment.LibraryId == libraryId && entryIds.Contains(assignment.CatalogEntryId))
            .ToListAsync(cancellationToken))
            .ToLookup(assignment => assignment.CatalogEntryId, assignment => assignment.CategoryId);
        IReadOnlyDictionary<Guid, CatalogDraftUse> drafts =
            await catalog.InspectAsync(libraryId, [.. books.Select(ToDraft)], cancellationToken);
        IReadOnlySet<Guid> covered = await covers.FindTouchedAsync(libraryId, entryIds, cancellationToken);
        return books.ToDictionary(book => book.CopyId, Use);

        AddedBookUse Use(AddedLibraryBook book)
        {
            CopyState[] held = [.. copies[book.CatalogEntryId]];
            CatalogDraftUse draft = drafts[book.CatalogEntryId];
            return draft == CatalogDraftUse.Edited
                ? AddedBookUse.Details
                : covered.Contains(book.CatalogEntryId)
                    ? AddedBookUse.Cover
                    : held is not [{ IsChanged: false } only] || only.Id != book.CopyId
                        ? AddedBookUse.Copy
                        // A category taken away leaves nothing to keep.
                        : categories[book.CatalogEntryId].Except(book.CategoryIds).Any()
                            ? AddedBookUse.Categories
                            : draft == CatalogDraftUse.Unchanged
                                ? AddedBookUse.Unchanged
                                : AddedBookUse.InUse;
        }
    }

    public async Task<IReadOnlyList<Guid>> FindUnusedCategoriesAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> categoryIds,
        IReadOnlyCollection<Guid> removedCatalogEntryIds,
        CancellationToken cancellationToken)
    {
        Guid[] removed = [.. removedCatalogEntryIds];
        return await Unchanged(libraryId, categoryIds)
            .Where(category => !database.Set<BookCategoryAssignment>().Any(assignment =>
                assignment.CategoryId == category.Id &&
                !removed.Contains(assignment.CatalogEntryId)))
            .Select(category => category.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<AddedLibraryBook> books,
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        ArgumentNullException.ThrowIfNull(categoryIds);
        Guid[] copyIds = [.. books.Select(book => book.CopyId)];
        int copies = await database.Set<Copy>()
            .Where(copy =>
                copy.LibraryId == libraryId &&
                copy.UpdatedAt == copy.CreatedAt &&
                copyIds.Contains(copy.Id))
            .ExecuteDeleteAsync(cancellationToken);
        // The categories of a book go with its entry in the catalogue.
        if (copies != copyIds.Length ||
            !await catalog.RemoveAsync(libraryId, [.. books.Select(ToDraft)], cancellationToken))
        {
            return false;
        }
        int categories = await Unchanged(libraryId, categoryIds)
            .Where(category => !database.Set<BookCategoryAssignment>().Any(assignment =>
                assignment.CategoryId == category.Id))
            .ExecuteDeleteAsync(cancellationToken);
        return categories == categoryIds.Count;
    }

    private IQueryable<BookCategory> Unchanged(Guid libraryId, IReadOnlyCollection<Guid> categoryIds)
    {
        Guid[] ids = [.. categoryIds];
        return database.Set<BookCategory>().Where(category =>
            category.LibraryId == libraryId &&
            // Another name, subject or parent moves the time.
            category.UpdatedAt == category.CreatedAt &&
            ids.Contains(category.Id) &&
            !database.Set<BookCategory>().Any(child => child.ParentId == category.Id));
    }

    private static CatalogAddedDraft ToDraft(AddedLibraryBook book) =>
        new(book.CatalogEntryId, book.EditionId, book.WorkId);

    private sealed record CopyState(Guid Id, Guid CatalogEntryId, bool IsChanged);
}
