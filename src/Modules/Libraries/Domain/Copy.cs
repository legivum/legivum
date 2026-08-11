using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Domain;

internal sealed class Copy
{
    public Guid Id { get; private set; }
    public CatalogEditionId CatalogEntryId { get; private set; }
    public Guid LibraryId { get; private set; }

    private Copy() { }

    public static Copy Create(Guid id, CatalogEditionId catalogEntryId, Guid libraryId)
    {
        return new Copy
        {
            Id = id,
            CatalogEntryId = catalogEntryId,
            LibraryId = libraryId
        };
    }
}
