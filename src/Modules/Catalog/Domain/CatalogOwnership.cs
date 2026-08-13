namespace Legivum.Modules.Catalog.Domain;

internal sealed class CatalogOwnership
{
    private CatalogOwnership(CatalogScope scope, Guid? ownerLibraryId, Guid scopeKey)
    {
        Scope = scope;
        OwnerLibraryId = ownerLibraryId;
        ScopeKey = scopeKey;
    }

    internal CatalogScope Scope { get; }
    internal Guid? OwnerLibraryId { get; }
    internal Guid ScopeKey { get; }

    internal static CatalogOwnership Shared { get; } =
        new(CatalogScope.Shared, null, Guid.Empty);

    internal static CatalogOwnership ForLibrary(Guid libraryId)
    {
        if (libraryId == Guid.Empty)
        {
            throw new ArgumentException("Catalog owner library is invalid.", nameof(libraryId));
        }

        return new CatalogOwnership(CatalogScope.Library, libraryId, libraryId);
    }
}

internal enum CatalogScope
{
    Shared,
    Library,
}

internal enum CatalogProvenance
{
    Manual,
}
