namespace Legivum.Modules.Libraries.Contracts;

public enum LibraryBookAccess
{
    NotFound,
    Read,
    Edit,
}

public interface ILibraryBookAccessReader
{
    // A write lease requires the caller's transaction and holds membership
    // stable until that transaction ends. The binding check covers shared editions.
    Task<LibraryBookAccess> ReadAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        bool acquireWriteLease,
        CancellationToken cancellationToken);
}
