using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Categories;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.PhoneCopies;

internal sealed class CopiedLibraryRemover(
    LegivumDbContext database,
    ILibraryBookImporter importer,
    BookCategoryService categoryService,
    ICatalogDraftRemover catalog,
    ILibraryBookCoverRemover covers,
    TimeProvider timeProvider) : ICopiedLibraryRemover
{
    public async Task<CopiedLibraryAccess> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        var found = await (
            from membership in database.Set<LibraryMembership>().AsNoTracking()
            join library in database.Set<Library>().AsNoTracking() on membership.LibraryId equals library.Id
            where membership.AccountId == accountId && membership.LibraryId == libraryId
            select new { membership.Role, library.PhoneCopyId, library.CreatedByAccountId })
            .SingleOrDefaultAsync(cancellationToken);
        return found is null
            ? CopiedLibraryAccess.NotFound
            : found.Role != LibraryRole.Owner || found.CreatedByAccountId != accountId
                ? CopiedLibraryAccess.Forbidden
                : found.PhoneCopyId is null
                    ? CopiedLibraryAccess.NotCopied
                    : CopiedLibraryAccess.Allowed;
    }

    public async Task LockAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A library must be taken back in a transaction.");
        }
        await database.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        // Covers first, as an upload does; then in the order of an import.
        await covers.LockAsync(cancellationToken);
        await importer.LockAsync(libraryId, cancellationToken);
        await categoryService.LockAsync(libraryId, cancellationToken);
        // A new copy, place, category, member or invitation refers to the library
        // and waits for this row.
        await database.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM libraries.libraries WHERE id = {libraryId} FOR UPDATE",
            cancellationToken);
    }

    public async Task<IReadOnlyList<HeldCopiedBook>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<CopiedLibraryBook> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        var copied = books.ToDictionary(book => book.CopyId);
        List<HeldRow> rows = await database.Database.SqlQuery<HeldRow>(
            $"""
            SELECT copy.id AS "CopyId",
                   copy.revision AS "CopyRevision",
                   copy.catalog_entry_id AS "CatalogEntryId",
                   binding.revision AS "DetailsRevision",
                   binding.edition_scope_key = copy.library_id AND NOT EXISTS (
                       SELECT 1 FROM catalog.editions other
                       WHERE other.work_id = edition.work_id AND other.id <> edition.id) AS "IsOwn",
                   edition.id AS "EditionId",
                   edition.work_id AS "WorkId",
                   edition.printed_title AS "Title",
                   EXISTS (
                       SELECT 1 FROM libraries.copies other
                       WHERE other.catalog_entry_id = copy.catalog_entry_id AND other.id <> copy.id) AS "HasOthers",
                   EXISTS (
                       SELECT 1 FROM libraries.book_categories assignment
                       WHERE assignment.catalog_entry_id = copy.catalog_entry_id) AS "HasCategories"
            FROM libraries.copies copy
            JOIN catalog.library_editions binding
              ON binding.id = copy.catalog_entry_id AND binding.library_id = copy.library_id
            JOIN catalog.editions edition
              ON edition.id = binding.edition_id AND edition.scope_key = binding.edition_scope_key
            WHERE copy.library_id = {libraryId}
            ORDER BY copy.created_at, copy.id
            """)
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<Guid, CatalogDraftUse> drafts = await catalog.InspectAsync(
            libraryId,
            [
                .. rows
                    .Where(row => copied.ContainsKey(row.CopyId))
                    .DistinctBy(row => row.CatalogEntryId)
                    .Select(row => new CatalogAddedDraft(
                        row.CatalogEntryId, row.EditionId, row.WorkId, copied[row.CopyId].DetailsRevision)),
            ],
            cancellationToken);
        Dictionary<Guid, HeldBookCover> looks = (await covers.ReadAsync(libraryId, cancellationToken))
            .ToDictionary(cover => cover.CatalogEntryId);
        return [.. rows.Select(Describe)];

        HeldCopiedBook Describe(HeldRow row)
        {
            HeldBookCover? look = looks.GetValueOrDefault(row.CatalogEntryId);
            var held = new CopiedLibraryBook(
                row.CopyId, row.CopyRevision, row.DetailsRevision, look?.Revision ?? 0);
            return new HeldCopiedBook(
                held,
                row.CatalogEntryId,
                row.EditionId,
                row.WorkId,
                row.Title,
                look?.PhotoCount ?? 0,
                copied.TryGetValue(row.CopyId, out CopiedLibraryBook? known) ? Use(row, held, known) : null);
        }

        AddedBookUse Use(HeldRow row, CopiedLibraryBook held, CopiedLibraryBook known) =>
            held.DetailsRevision != known.DetailsRevision
                ? AddedBookUse.Details
                : held.CoverRevision != known.CoverRevision
                    ? AddedBookUse.Cover
                    : held.CopyRevision != known.CopyRevision || row.HasOthers
                        ? AddedBookUse.Copy
                        : row.HasCategories
                            ? AddedBookUse.Categories
                            : row.IsOwn && drafts[row.CatalogEntryId] == CatalogDraftUse.Unchanged
                                ? AddedBookUse.Unchanged
                                : AddedBookUse.InUse;
    }

    public async Task<CopiedLibraryRest> FindRestAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> copiedPlaceIds,
        IReadOnlyCollection<Guid> removedCopyIds,
        CancellationToken cancellationToken)
    {
        Guid[] removed = [.. removedCopyIds];
        var places = await database.Set<Location>()
            .AsNoTracking()
            .Where(place => place.LibraryId == libraryId)
            .Select(place => new { place.Id, place.ParentLocationId })
            .ToDictionaryAsync(place => place.Id, place => place.ParentLocationId, cancellationToken);
        IQueryable<Copy> remaining = database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && !removed.Contains(copy.Id));
        // A place stays with the books that stand in it or once stood there, and
        // with the places inside it.
        HashSet<Guid> needed = [.. places.Keys.Except(copiedPlaceIds)];
        needed.UnionWith(await remaining
            .Where(copy => copy.LocationId != null)
            .Select(copy => copy.LocationId!.Value)
            .ToListAsync(cancellationToken));
        foreach (CopyLocationHistory move in await database.Set<CopyLocationHistory>()
            .AsNoTracking()
            .Where(move => move.LibraryId == libraryId && !removed.Contains(move.CopyId))
            .ToListAsync(cancellationToken))
        {
            needed.UnionWith(new[] { move.PreviousLocationId, move.NewLocationId }.OfType<Guid>());
        }
        foreach (Guid place in needed.ToArray())
        {
            for (Guid? above = places[place]; above is Guid parent && needed.Add(parent); above = places[parent])
            {
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CopiedLibraryStay? stay =
            await remaining.AnyAsync(cancellationToken) ? CopiedLibraryStay.Books
            : needed.Count > 0 ? CopiedLibraryStay.Places
            : await database.Set<BookCategory>().AnyAsync(
                category => category.LibraryId == libraryId, cancellationToken) ? CopiedLibraryStay.Categories
            : await database.Set<LibraryMembership>().AnyAsync(
                member => member.LibraryId == libraryId && member.Role != LibraryRole.Owner,
                cancellationToken) ? CopiedLibraryStay.Members
            : await database.Set<LibraryInvitation>().AnyAsync(
                invitation => invitation.LibraryId == libraryId &&
                    invitation.ConsumedAt == null &&
                    invitation.RevokedAt == null &&
                    invitation.ExpiresAt > now,
                cancellationToken) ? CopiedLibraryStay.Invitations
            : null;
        return new([.. places.Keys.Except(needed).Order()], stay);
    }

    public async Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<HeldCopiedBook> books,
        CopiedLibraryRest rest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        ArgumentNullException.ThrowIfNull(rest);
        RecordRevision[] copies = [.. books.Select(book => new RecordRevision(book.Book.CopyId, book.Book.CopyRevision))];
        if (!await covers.RemoveAsync(
                libraryId,
                [
                    .. books
                        .Where(book => book.Book.CoverRevision > 0)
                        .Select(book => new HeldBookCover(
                            book.CatalogEntryId, book.Book.CoverRevision, book.PhotoCount)),
                ],
                cancellationToken) ||
            !await copies.DeleteAsync(
                (revision, ids) => database.Set<Copy>().Where(copy =>
                    copy.LibraryId == libraryId && copy.Revision == revision && ids.Contains(copy.Id)),
                cancellationToken) ||
            !await catalog.RemoveAsync(
                libraryId,
                [
                    .. books.Select(book => new CatalogAddedDraft(
                        book.CatalogEntryId, book.EditionId, book.WorkId, book.Book.DetailsRevision)),
                ],
                cancellationToken))
        {
            return false;
        }
        Guid[] placeIds = [.. rest.PlaceIds];
        if (await database.Set<Location>()
                .Where(place => place.LibraryId == libraryId && placeIds.Contains(place.Id))
                .ExecuteDeleteAsync(cancellationToken) != placeIds.Length)
        {
            return false;
        }
        if (rest.Stay is not null)
        {
            return true;
        }
        await catalog.RemoveUnusedNamesAsync(libraryId, cancellationToken);
        // Its membership and old invitations go with it; the other devices of the
        // account learn of it as of any library it leaves.
        return await database.Set<Library>()
            .Where(library => library.Id == libraryId && library.PhoneCopyId != null)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }

    private sealed record HeldRow(
        Guid CopyId,
        long CopyRevision,
        Guid CatalogEntryId,
        long DetailsRevision,
        bool IsOwn,
        Guid EditionId,
        Guid WorkId,
        string Title,
        bool HasOthers,
        bool HasCategories);
}
