namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryReadingAccessQuery(
    Guid AccountId,
    Guid LibraryId,
    Guid CatalogEntryId,
    Guid? CopyId);

public interface ILibraryReadingAccessReader
{
    Task<bool> CanAccessAsync(
        LibraryReadingAccessQuery query,
        CancellationToken cancellationToken);
}
