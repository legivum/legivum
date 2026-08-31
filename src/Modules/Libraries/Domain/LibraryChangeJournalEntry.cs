namespace Legivum.Modules.Libraries.Domain;

internal enum LibraryChangeState
{
    Upserted,
    Removed,
}

internal sealed class LibraryChangeJournalEntry
{
    private LibraryChangeJournalEntry()
    {
    }

    internal Guid AccountId { get; private set; }

    internal Guid LibraryId { get; private set; }

    internal LibraryChangeState State { get; private set; }

    internal long Version { get; private set; }

    internal DateTimeOffset OccurredAt { get; private set; }

    internal DateTimeOffset? RemovedExpiresAt { get; private set; }
}
