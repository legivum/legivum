using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Domain;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Intake.Features.Imports;

/// <summary>
/// Compares rows of a book list with a library and adds them. Every module
/// keeps its own part; this service puts them into one transaction per book, so
/// a break leaves whole books only and the same rows can be sent again.
/// </summary>
internal sealed class BookImportService(
    LegivumDbContext database,
    ILibraryBookImporter books,
    IReadingImporter readings,
    IToReadImporter toRead,
    ICatalogReadingTargetReader catalogTargets,
    TimeProvider timeProvider)
{
    internal const int MaximumPreviewRows = 200;
    internal const int MaximumAddedRows = 50;

    /// <summary>Says what adding the rows would do. Writes nothing.</summary>
    internal async Task<BookImportResult> PreviewAsync(
        Guid accountId,
        Guid libraryId,
        ImportBooksRequest request,
        CancellationToken cancellationToken)
    {
        BookImportStatus status = await CheckAsync(
            accountId, libraryId, request, MaximumPreviewRows, cancellationToken);
        if (status != BookImportStatus.Ok)
        {
            return new(status);
        }
        Dictionary<string, ImportRow> rows = ReadRows(libraryId, request);
        Dictionary<string, RowPlan> plans = await PlanAsync(
            accountId, libraryId, [.. rows.Values], cancellationToken);
        return Answer(request, sourceId => plans.TryGetValue(sourceId, out RowPlan? plan)
            ? plan.ToResponse()
            : Invalid(sourceId));
    }

    internal async Task<BookImportResult> AddAsync(
        Guid accountId,
        Guid libraryId,
        ImportBooksRequest request,
        CancellationToken cancellationToken)
    {
        BookImportStatus status = await CheckAsync(
            accountId, libraryId, request, MaximumAddedRows, cancellationToken);
        if (status != BookImportStatus.Ok)
        {
            return new(status);
        }
        if (request.ImportId is Guid importId &&
            await database.Set<BookImport>().AsNoTracking()
                .SingleOrDefaultAsync(known => known.Id == importId, cancellationToken) is { } import)
        {
            if (!import.BelongsTo(accountId, libraryId) || import.Source != request.Source)
            {
                return new(BookImportStatus.Invalid);
            }
            if (import.UndoneAt is not null)
            {
                return new(BookImportStatus.Undone);
            }
        }
        Dictionary<string, ImportRow> rows = ReadRows(libraryId, request);
        var added = new Dictionary<string, ImportRowResponse>(StringComparer.Ordinal);
        foreach (ImportRow row in rows.Values.Where(row => row.Place != ImportPlace.None))
        {
            await RunAsync(accountId, libraryId, request, [row], added, cancellationToken);
        }
        // Every change of the list of books to read loads all of it, so the
        // rows that only go there are added together.
        ImportRow[] listed = [.. rows.Values.Where(row => row.Place == ImportPlace.None)];
        if (listed.Length > 0)
        {
            await RunAsync(accountId, libraryId, request, listed, added, cancellationToken);
        }
        return Answer(request, sourceId => added.GetValueOrDefault(sourceId) ?? Invalid(sourceId));
    }

    private async Task RunAsync(
        Guid accountId,
        Guid libraryId,
        ImportBooksRequest request,
        ImportRow[] rows,
        Dictionary<string, ImportRowResponse> added,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await books.LockAsync(libraryId, cancellationToken);
            // Planned again under the lock: the library may have changed since
            // the reader looked, also by the row before this one.
            Dictionary<string, RowPlan> plans = await PlanAsync(accountId, libraryId, rows, cancellationToken);
            foreach (RowPlan plan in plans.Values)
            {
                await StageBookAsync(accountId, libraryId, plan, cancellationToken);
            }
            IReadOnlyDictionary<string, Guid> entries = await toRead.StageAsync(
                accountId,
                [.. plans.Values
                    .Where(plan => plan.Adds.Contains(ImportAddition.ToRead))
                    .Select(plan => plan.Row.ToRead(plan.WorkId))],
                cancellationToken);
            if (request.ImportId is Guid importId)
            {
                await RememberAsync(
                    importId, accountId, libraryId, request.Source, plans.Values, entries, cancellationToken);
            }
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            foreach (RowPlan plan in plans.Values)
            {
                added[plan.Row.SourceId] = plan.ToResponse();
            }
        }
        catch (TooManyCategoriesException)
        {
            Fail("TooManyCategories");
        }
        catch (DbUpdateException)
        {
            // Another request, not an import, was in the way.
            Fail(null);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }

        void Fail(string? problem)
        {
            foreach (ImportRow row in rows)
            {
                added[row.SourceId] = new ImportRowResponse(
                    row.SourceId, "Failed", [], Problem: problem);
            }
        }
    }

    // In the transaction that adds the books, so nothing is added and forgotten.
    private async Task RememberAsync(
        Guid importId,
        Guid accountId,
        Guid libraryId,
        string source,
        IEnumerable<RowPlan> plans,
        IReadOnlyDictionary<string, Guid> entries,
        CancellationToken cancellationToken)
    {
        BookImportRow[] rows =
        [
            .. plans
                .Select(plan => plan.ToRecord(
                    importId,
                    entries.TryGetValue(plan.Row.Book.Key, out Guid entryId) ? entryId : null))
                .Where(row => row.AddsSomething),
        ];
        if (rows.Length == 0)
        {
            return;
        }
        // The lock of the library keeps two parts of one list from making it twice.
        BookImport? import = await database.Set<BookImport>()
            .SingleOrDefaultAsync(known => known.Id == importId, cancellationToken);
        if (import is null)
        {
            import = BookImport.Create(importId, libraryId, accountId, source, timeProvider.GetUtcNow());
            database.Add(import);
        }
        else if (!import.BelongsTo(accountId, libraryId) || import.UndoneAt is not null)
        {
            throw new DbUpdateException("The import was undone in this very moment.");
        }
        foreach (BookImportRow row in rows)
        {
            import.Add(row);
        }
    }

    private async Task StageBookAsync(
        Guid accountId,
        Guid libraryId,
        RowPlan plan,
        CancellationToken cancellationToken)
    {
        ReadingImportBook book;
        if (plan.Adds.Contains(ImportAddition.Book))
        {
            ImportedBook created = await books.StageAsync(
                accountId,
                libraryId,
                plan.Row.Book,
                plan.Row.Place == ImportPlace.Archive,
                plan.Row.Categories,
                cancellationToken);
            plan.WorkId = created.WorkId;
            plan.Created = created;
            book = new(created.WorkId, created.EditionId, created.CopyId, created.Title, IsNew: true);
        }
        else if (plan is { Target: { } target, Match: { } match } &&
            plan.Adds.Any(addition => addition is
                ImportAddition.Reading or ImportAddition.Rating or ImportAddition.Notes))
        {
            book = new(target.WorkId, target.EditionId, match.CopyId, target.Title, IsNew: false);
        }
        else
        {
            return;
        }
        plan.Staged = await readings.StageAsync(accountId, book, plan.Row.Reading, cancellationToken);
    }

    private async Task<Dictionary<string, RowPlan>> PlanAsync(
        Guid accountId,
        Guid libraryId,
        ImportRow[] rows,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, BookImportMatch> matches = await books.MatchAsync(
            accountId, libraryId, [.. rows.Select(row => row.Book)], cancellationToken);
        var plans = new Dictionary<string, RowPlan>(StringComparer.Ordinal);
        foreach (ImportRow row in rows)
        {
            BookImportMatch? match = matches.GetValueOrDefault(row.Book.Key);
            var plan = RowPlan.Create(row, match);
            if (plan is { NeedsTarget: true, Match: { } known })
            {
                plan.Target = await catalogTargets.ReadAsync(
                    new CatalogReadingTargetQuery(
                        CatalogReadingTargetKind.LibraryCatalogEntry,
                        known.CatalogEntryId),
                    cancellationToken);
                plan.WorkId = plan.Target?.WorkId;
            }
            plans[row.SourceId] = plan;
        }

        RowPlan[] completed = [.. plans.Values.Where(plan => plan.MayComplete && plan.WorkId is not null)];
        IReadOnlyList<ReadingImportParts> missing = await readings.FindMissingAsync(
            accountId,
            [.. completed.Select(plan => (plan.WorkId!.Value, plan.Row.Reading))],
            cancellationToken);
        for (int index = 0; index < completed.Length; index++)
        {
            completed[index].Add(missing[index]);
        }

        RowPlan[] listed = [.. plans.Values.Where(plan => plan.MayBeListed)];
        IReadOnlySet<string> notListed = await toRead.FindMissingAsync(
            accountId,
            [.. listed.Select(plan => plan.Row.ToRead(plan.WorkId))],
            cancellationToken);
        foreach (RowPlan plan in listed)
        {
            plan.List(notListed.Contains(plan.Row.Book.Key));
        }
        return plans;
    }

    private async Task<BookImportStatus> CheckAsync(
        Guid accountId,
        Guid libraryId,
        ImportBooksRequest request,
        int maximumRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Who may not import learns nothing about the request either.
        switch (await books.AuthorizeAsync(accountId, libraryId, cancellationToken))
        {
            case BookImportAccess.NotFound:
                return BookImportStatus.NotFound;
            case BookImportAccess.Forbidden:
                return BookImportStatus.Forbidden;
        }
        return request.Rows is null or { Count: 0 } ||
            request.Rows.Count > maximumRows ||
            string.IsNullOrEmpty(request.Source) ||
            request.Source.Length > BookImport.MaximumSourceLength ||
            request.ImportId == Guid.Empty ||
            !request.Source.All(character => char.IsAsciiLetterLower(character) || character == '-') ||
            request.Rows.Any(row => row is null ||
                string.IsNullOrWhiteSpace(row.SourceId) ||
                row.SourceId.Length > ImportRow.MaximumSourceIdLength) ||
            request.Rows.DistinctBy(row => row.SourceId, StringComparer.Ordinal).Count() != request.Rows.Count
                ? BookImportStatus.Invalid
                : BookImportStatus.Ok;
    }

    // Leaves out rows that cannot be stored, so they never stop the others.
    private Dictionary<string, ImportRow> ReadRows(Guid libraryId, ImportBooksRequest request)
    {
        var rows = new Dictionary<string, ImportRow>(StringComparer.Ordinal);
        foreach (ImportBookRow sent in request.Rows)
        {
            if (ImportRow.Read(request.Source, sent) is { } row &&
                books.IsValid(libraryId, sent.Book, row.Categories) &&
                readings.IsValid(row.Reading) &&
                (!row.IsToRead || toRead.IsValid(row.ToRead(null))))
            {
                rows.Add(row.SourceId, row);
            }
        }
        return rows;
    }

    private static BookImportResult Answer(
        ImportBooksRequest request,
        Func<string, ImportRowResponse> read) =>
        new(BookImportStatus.Ok, new ImportBooksResponse(
            [.. request.Rows.Select(row => read(row.SourceId))]));

    private static ImportRowResponse Invalid(string sourceId) => new(sourceId, "Invalid", []);
}

internal sealed record BookImportResult(
    BookImportStatus Status,
    ImportBooksResponse? Response = null);

internal enum BookImportStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
    // The import was undone, so nothing may be added to it any more.
    Undone,
    // What the reader agreed to is no longer what would happen.
    Changed,
}
