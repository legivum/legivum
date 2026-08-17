namespace Legivum.Modules.Libraries.Domain;

internal sealed class CopyLocationHistory
{
    private CopyLocationHistory()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid CopyId { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid? PreviousLocationId { get; private set; }
    internal Guid? NewLocationId { get; private set; }
    internal Guid MovedByAccountId { get; private set; }
    internal long CopyRevision { get; private set; }
    internal DateTimeOffset MovedAt { get; private set; }

    internal static CopyLocationHistory Create(
        Guid copyId,
        Guid libraryId,
        Guid? previousLocationId,
        Guid? newLocationId,
        Guid movedByAccountId,
        long copyRevision,
        DateTimeOffset movedAt)
    {
        if (copyId == Guid.Empty || libraryId == Guid.Empty ||
            movedByAccountId == Guid.Empty || copyRevision < 2 ||
            previousLocationId == newLocationId || movedAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Copy location history values are invalid.");
        }

        return new CopyLocationHistory
        {
            Id = Guid.CreateVersion7(),
            CopyId = copyId,
            LibraryId = libraryId,
            PreviousLocationId = previousLocationId,
            NewLocationId = newLocationId,
            MovedByAccountId = movedByAccountId,
            CopyRevision = copyRevision,
            MovedAt = movedAt,
        };
    }
}
