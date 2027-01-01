using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Domain;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Intake.Features.Imports;

/// <summary>
/// Takes back what an import added and nobody has changed or used since. It
/// decides book by book: a book that stays keeps all the import said about it.
/// </summary>
internal sealed class BookImportUndoService(
    LegivumDbContext database,
    ILibraryBookImporter access,
    ILibraryBookImportUndo books,
    IReadingImportUndo readings,
    IToReadImportUndo toRead,
    TimeProvider timeProvider)
{
    private const int MaximumListedImports = 50;
    private const int MaximumNamedBooks = 100;

    internal async Task<BookImportUndoResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refused)
        {
            return new(refused);
        }
        List<BookImport> imports = await Own(accountId, libraryId)
            .AsNoTracking()
            .OrderByDescending(import => import.CreatedAt)
            .ThenByDescending(import => import.Id)
            .Take(MaximumListedImports)
            .ToListAsync(cancellationToken);
        return new(BookImportStatus.Ok, List: new BookImportListResponse([.. imports.Select(Describe)]));
    }

    /// <summary>Says what undoing the import would do. Changes nothing.</summary>
    internal async Task<BookImportUndoResult> PreviewAsync(
        Guid accountId,
        Guid libraryId,
        Guid importId,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refused)
        {
            return new(refused);
        }
        BookImport? import = await Own(accountId, libraryId)
            .AsNoTracking()
            .Include(candidate => candidate.Rows)
            .SingleOrDefaultAsync(candidate => candidate.Id == importId, cancellationToken);
        if (import is null)
        {
            return new(BookImportStatus.NotFound);
        }
        if (import.UndoneAt is not null)
        {
            return new(BookImportStatus.Undone);
        }
        UndoPlan plan = await PlanAsync(import, cancellationToken);
        return new(BookImportStatus.Ok, Preview: new BookImportUndoPreviewResponse(
            Describe(import),
            plan.Count(),
            plan.Kept.Count,
            [.. plan.Kept.Take(MaximumNamedBooks)],
            plan.Token()));
    }

    /// <summary>
    /// Removes what the token stands for, all or nothing. An import that was
    /// undone before is answered as it ended, and nothing more happens.
    /// </summary>
    internal async Task<BookImportUndoResult> UndoAsync(
        Guid accountId,
        Guid libraryId,
        Guid importId,
        UndoBookImportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await books.LockAsync(libraryId, cancellationToken);
            await toRead.LockAsync(accountId, cancellationToken);
            // Everything is read after the locks, also whether the account may
            // still change the library.
            if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refused)
            {
                return new(refused);
            }
            BookImport? import = await Own(accountId, libraryId)
                .SingleOrDefaultAsync(candidate => candidate.Id == importId, cancellationToken);
            if (import is null)
            {
                return new(BookImportStatus.NotFound);
            }
            if (import.UndoneAt is not null)
            {
                return new(BookImportStatus.Ok, Import: Describe(import));
            }
            await database.Entry(import).Collection(candidate => candidate.Rows).LoadAsync(cancellationToken);
            UndoPlan plan = await PlanAsync(import, cancellationToken);
            if (plan.IsEmpty ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(plan.Token()),
                    Encoding.UTF8.GetBytes(request.ConfirmationToken ?? string.Empty)) ||
                !await readings.RemoveAsync(accountId, plan.Readings, cancellationToken))
            {
                return new(BookImportStatus.Changed);
            }
            await toRead.StageAsync(accountId, plan.EntryIds, plan.ReturningIds, cancellationToken);
            if (!await books.RemoveAsync(libraryId, plan.Books, plan.CategoryIds, cancellationToken))
            {
                return new(BookImportStatus.Changed);
            }
            DateTimeOffset now = timeProvider.GetUtcNow();
            // As the database keeps it, so that a repeated request reads the same.
            import.Undo(plan.Kept.Count, now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond)));
            await database.SaveChangesAsync(cancellationToken);
            await database.Set<BookImportRow>()
                .Where(row => row.ImportId == importId)
                .ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BookImportStatus.Ok, Import: Describe(import));
        }
        catch (Exception exception) when (IsConflict(exception))
        {
            // Somebody used one of the books in this very moment. Nothing was
            // removed, and the reader looks again.
            return new(BookImportStatus.Changed);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    private async Task<UndoPlan> PlanAsync(BookImport import, CancellationToken cancellationToken)
    {
        // Two entries of a list can be one book: then they stay or go together.
        Group[] groups =
        [
            .. import.Rows
                .OrderBy(row => row.Id)
                .GroupBy(row => row.WorkId ?? row.Id)
                .Select(rows => new Group([.. rows])),
        ];
        Group[] known = [.. groups.Where(group => group.WorkId is not null)];
        AddedLibraryBook[] added = [.. groups.Where(group => group.Book is not null).Select(group => group.Book!)];
        IReadOnlyDictionary<Guid, AddedBookUse> bookUse =
            await books.InspectAsync(import.LibraryId, added, cancellationToken);
        IReadOnlyDictionary<Guid, PresentReadingParts> parts = await readings.InspectAsync(
            import.AccountId,
            [.. known.Select(group => group.Parts())],
            cancellationToken);
        AddedToReadState listed = await toRead.InspectAsync(
            import.AccountId,
            new AddedToRead(
                [.. groups.SelectMany(group => group.EntryIds)],
                [.. added.Select(book => book.WorkId)],
                [.. parts.Values.SelectMany(part => part.AttemptIds)]),
            cancellationToken);

        var kept = new List<KeptImportedBookResponse>();
        var going = new List<Group>();
        foreach (Group group in groups)
        {
            if (Reason(group) is string reason)
            {
                kept.AddRange(group.Rows.Select(row => new KeptImportedBookResponse(row.Title, reason)));
            }
            else
            {
                going.Add(group);
            }
        }
        AddedLibraryBook[] goingBooks = [.. going.Where(group => group.Book is not null).Select(group => group.Book!)];
        PresentReadingParts[] goingParts = [.. going.Where(group => group.WorkId is not null).Select(group => parts[group.WorkId!.Value])];
        Guid[] goingEntries = [.. going.SelectMany(group => group.EntryIds)];
        return new UndoPlan(
            goingBooks,
            goingParts,
            goingEntries,
            goingEntries.Count(listed.ListedEntryIds.Contains),
            await books.FindUnusedCategoriesAsync(
                import.LibraryId,
                // Also one that came with a book that stays, if the reader took it
                // away from that book.
                [.. import.Rows.SelectMany(row => row.NewCategoryIds).Distinct()],
                [.. goingBooks.Select(book => book.CatalogEntryId)],
                cancellationToken),
            await toRead.FindReturningAsync(
                import.AccountId,
                [.. goingParts.SelectMany(part => part.AttemptIds)],
                goingEntries,
                cancellationToken),
            kept);

        string? Reason(Group group)
        {
            AddedBookUse book = group.Book is null ? AddedBookUse.Unchanged : bookUse[group.Book.CopyId];
            AddedReadingUse reading = group.WorkId is Guid workId ? parts[workId].Use : AddedReadingUse.Unchanged;
            bool isBook = group.Book is not null;
            return book is not (AddedBookUse.Unchanged or AddedBookUse.InUse)
                ? book.ToString()
                : reading == AddedReadingUse.Changed
                    ? "Reading"
                    : group.EntryIds.Any(listed.ChangedEntryIds.Contains) ||
                        isBook && listed.ListedWorkIds.Contains(group.WorkId!.Value)
                        ? "ToRead"
                        : book == AddedBookUse.InUse || reading == AddedReadingUse.InUse ||
                            isBook && listed.WorkIdsInUse.Contains(group.WorkId!.Value)
                            ? "InUse"
                            : null;
        }
    }

    private async Task<BookImportStatus?> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await access.AuthorizeAsync(accountId, libraryId, cancellationToken) switch
        {
            BookImportAccess.Allowed => null,
            BookImportAccess.Forbidden => BookImportStatus.Forbidden,
            _ => BookImportStatus.NotFound,
        };

    private IQueryable<BookImport> Own(Guid accountId, Guid libraryId) =>
        database.Set<BookImport>().Where(import =>
            import.AccountId == accountId && import.LibraryId == libraryId);

    private static BookImportResponse Describe(BookImport import) => new(
        import.Id,
        import.Source,
        import.CreatedAt,
        import.BookCount,
        import.UndoneAt,
        import.KeptCount);

    private static bool IsConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException ||
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState is
            PostgresErrorCodes.ForeignKeyViolation or
            PostgresErrorCodes.DeadlockDetected or
            PostgresErrorCodes.SerializationFailure;

    // The entries of the list that are about one work.
    private sealed class Group(BookImportRow[] rows)
    {
        internal BookImportRow[] Rows { get; } = rows;
        internal Guid? WorkId { get; } = rows[0].WorkId;
        internal Guid[] EntryIds { get; } =
            [.. rows.Where(row => row.ListEntryId is not null).Select(row => row.ListEntryId!.Value)];
        internal AddedLibraryBook? Book { get; } = rows
            .Where(row => row.CopyId is not null)
            .Select(row => new AddedLibraryBook(
                row.WorkId!.Value,
                row.EditionId!.Value,
                row.CatalogEntryId!.Value,
                row.CopyId!.Value,
                row.CategoryIds))
            .FirstOrDefault();

        internal AddedReadingParts Parts() => new(
            WorkId!.Value,
            Book is not null,
            [.. Rows.Where(row => row.ReadingId is not null).Select(row => row.ReadingId!.Value)],
            [.. Rows.Where(row => row.RatingId is not null).Select(row => row.RatingId!.Value)],
            [.. Rows.SelectMany(row => row.NoteIds)]);
    }

    private sealed record UndoPlan(
        IReadOnlyList<AddedLibraryBook> Books,
        IReadOnlyList<PresentReadingParts> Readings,
        IReadOnlyList<Guid> EntryIds,
        int ListedCount,
        IReadOnlyList<Guid> CategoryIds,
        IReadOnlyList<Guid> ReturningIds,
        IReadOnlyList<KeptImportedBookResponse> Kept)
    {
        internal bool IsEmpty => !Removed().Any();

        internal BookImportRemovalResponse Count() => new(
            Books.Count,
            Readings.Sum(part => part.ReadingIds.Count),
            Readings.Sum(part => part.RatingIds.Count),
            Readings.Sum(part => part.NoteIds.Count),
            ListedCount,
            CategoryIds.Count,
            ReturningIds.Count);

        // Another set of records is another token, so nothing goes that the
        // reader was not told about.
        internal string Token() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\n', Removed().Concat(ReturningIds).Order().Select(id => id.ToString("N"))))));

        private IEnumerable<Guid> Removed() =>
            Books.SelectMany(book => new[] { book.CopyId, book.CatalogEntryId })
                .Concat(Readings.SelectMany(part => part.ReadingIds
                    .Concat(part.AttemptIds)
                    .Concat(part.RatingIds)
                    .Concat(part.NoteIds)))
                .Concat(EntryIds)
                .Concat(CategoryIds);
    }
}

internal sealed record BookImportUndoResult(
    BookImportStatus Status,
    BookImportListResponse? List = null,
    BookImportUndoPreviewResponse? Preview = null,
    BookImportResponse? Import = null);
