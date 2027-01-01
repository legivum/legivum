namespace Legivum.Modules.Intake.Domain;

/// <summary>
/// One list a reader brought into a library. It remembers what was added, so
/// that the reader can take exactly that back.
/// </summary>
internal sealed class BookImport
{
    internal const int MaximumSourceLength = 40;

    private readonly List<BookImportRow> rows = [];

    private BookImport()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid AccountId { get; private set; }
    internal string Source { get; private set; } = string.Empty;
    internal DateTimeOffset CreatedAt { get; private set; }
    // The books the import added something for, also after it was undone.
    internal int BookCount { get; private set; }
    internal DateTimeOffset? UndoneAt { get; private set; }
    internal int? KeptCount { get; private set; }
    // What is remembered is no longer needed once the import was undone.
    internal IReadOnlyCollection<BookImportRow> Rows => rows;

    internal static BookImport Create(
        Guid id,
        Guid libraryId,
        Guid accountId,
        string source,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || libraryId == Guid.Empty || accountId == Guid.Empty ||
            source.Length is 0 or > MaximumSourceLength || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Import values are invalid.");
        }
        return new BookImport
        {
            Id = id,
            LibraryId = libraryId,
            AccountId = accountId,
            Source = source,
            CreatedAt = now,
        };
    }

    internal bool BelongsTo(Guid accountId, Guid libraryId) =>
        AccountId == accountId && LibraryId == libraryId;

    internal void Add(BookImportRow row)
    {
        EnsureNotUndone();
        rows.Add(row);
        BookCount++;
    }

    internal void Undo(int keptCount, DateTimeOffset now)
    {
        EnsureNotUndone();
        ArgumentOutOfRangeException.ThrowIfNegative(keptCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keptCount, BookCount);
        UndoneAt = now > CreatedAt ? now : CreatedAt;
        KeptCount = keptCount;
    }

    private void EnsureNotUndone()
    {
        if (UndoneAt is not null)
        {
            throw new InvalidOperationException("The import was undone.");
        }
    }
}

/// <summary>What one entry of the list added. Only IDs; the records are elsewhere.</summary>
internal sealed class BookImportRow
{
    private BookImportRow()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid ImportId { get; private set; }
    internal string Title { get; private set; } = string.Empty;
    // Null for a book that is only known by its title on the list to read.
    internal Guid? WorkId { get; private set; }
    // These three only when the import added the book itself.
    internal Guid? EditionId { get; private set; }
    internal Guid? CatalogEntryId { get; private set; }
    internal Guid? CopyId { get; private set; }
    internal Guid[] CategoryIds { get; private set; } = [];
    // Categories the library did not have before.
    internal Guid[] NewCategoryIds { get; private set; } = [];
    internal Guid? ReadingId { get; private set; }
    internal Guid? RatingId { get; private set; }
    internal Guid[] NoteIds { get; private set; } = [];
    internal Guid? ListEntryId { get; private set; }

    internal static BookImportRow Create(Guid importId, string title, Guid? workId)
    {
        if (importId == Guid.Empty || workId == Guid.Empty || string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Import row values are invalid.");
        }
        return new BookImportRow
        {
            Id = Guid.CreateVersion7(),
            ImportId = importId,
            Title = title,
            WorkId = workId,
        };
    }

    internal BookImportRow WithBook(
        Guid editionId,
        Guid catalogEntryId,
        Guid copyId,
        IEnumerable<Guid> categoryIds,
        IEnumerable<Guid> newCategoryIds)
    {
        if (WorkId is null)
        {
            throw new InvalidOperationException("An added book has a work.");
        }
        EditionId = editionId;
        CatalogEntryId = catalogEntryId;
        CopyId = copyId;
        CategoryIds = [.. categoryIds];
        NewCategoryIds = [.. newCategoryIds];
        return this;
    }

    internal BookImportRow WithReading(Guid? readingId, Guid? ratingId, IEnumerable<Guid> noteIds)
    {
        ReadingId = readingId;
        RatingId = ratingId;
        NoteIds = [.. noteIds];
        return this;
    }

    internal BookImportRow WithListEntry(Guid? listEntryId)
    {
        ListEntryId = listEntryId;
        return this;
    }

    internal bool AddsSomething => CopyId is not null || ReadingId is not null ||
        RatingId is not null || NoteIds.Length > 0 || ListEntryId is not null;
}
