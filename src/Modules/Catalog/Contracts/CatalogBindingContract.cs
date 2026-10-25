namespace Legivum.Modules.Catalog.Contracts;

public interface ICatalogBindingReader
{
    Task<bool> ExistsAsync(Guid libraryId, Guid catalogEntryId, CancellationToken cancellationToken);
}
