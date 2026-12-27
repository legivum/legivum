namespace Legivum.Modules.Reading.Contracts;

// A reading that has just become finished, in the caller's transaction.
public sealed record ReadingCompleted(
    Guid AccountId,
    Guid WorkId,
    Guid AttemptId,
    DateTimeOffset OccurredAt);

/// <summary>
/// Lets another module change what belongs to it when a reading is finished.
/// Reading owns the transaction and SaveChanges, so both commit or neither.
/// </summary>
public interface IReadingCompletionHandler
{
    Task StageAsync(ReadingCompleted completed, CancellationToken cancellationToken);
}

public sealed record OpenReading(Guid ReadingId, string Status);

public interface IOpenReadingReader
{
    // Keyed by work: the account's readings in progress or paused.
    Task<IReadOnlyDictionary<Guid, OpenReading>> ReadAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> workIds,
        CancellationToken cancellationToken);
}

public interface IFinishedReadingCounter
{
    // Readings the account finished in the year, by their date or by the year
    // when that is all the reader knows.
    Task<int> CountInYearAsync(
        Guid accountId,
        int year,
        CancellationToken cancellationToken);
}
