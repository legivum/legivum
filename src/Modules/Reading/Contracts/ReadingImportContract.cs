namespace Legivum.Modules.Reading.Contracts;

// What another list says about one book. The key names the entry there.
public sealed record ReadingImport(
    string Key,
    // Null when the list says nothing about reading it.
    ImportedReading? Reading,
    decimal? Stars,
    IReadOnlyList<string> Notes);

public enum ImportedReadingStatus
{
    Reading,
    Finished,
    // Set aside without finishing it.
    Abandoned,
}

// A reading that ended has the date, only the year, or neither when the list
// does not say.
public sealed record ImportedReading(
    ImportedReadingStatus Status,
    DateOnly? FinishedOn = null,
    int? FinishedYear = null);

public sealed record ReadingImportBook(
    Guid WorkId,
    Guid? EditionId,
    Guid? CopyId,
    string Title,
    // The work was made for this import, so nothing can be known about it yet.
    bool IsNew);

[Flags]
public enum ReadingImportParts
{
    None = 0,
    Reading = 1,
    Rating = 2,
    Notes = 4,
}

// The records a staged import is made of; null or empty for what it does not add.
public sealed record StagedReadingImport(
    Guid? ReadingId,
    Guid? RatingId,
    IReadOnlyList<Guid> NoteIds);

/// <summary>
/// Adds readings, ratings and notes of another list to the account. What the
/// reader recorded here always stays as it is. The caller owns the transaction
/// and SaveChanges.
/// </summary>
public interface IReadingImporter
{
    bool IsValid(ReadingImport import);

    // Which parts the account does not have yet, in the order of the books.
    Task<IReadOnlyList<ReadingImportParts>> FindMissingAsync(
        Guid accountId,
        IReadOnlyList<(Guid WorkId, ReadingImport Import)> books,
        CancellationToken cancellationToken);

    Task<StagedReadingImport> StageAsync(
        Guid accountId,
        ReadingImportBook book,
        ReadingImport import,
        CancellationToken cancellationToken);
}
