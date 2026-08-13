namespace Legivum.Modules.Catalog.Domain;

internal sealed class EditionIdentifier
{
    private EditionIdentifier()
    {
    }

    internal Guid EditionId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal EditionIdentifierType Type { get; private set; }
    internal string Value { get; private set; } = string.Empty;

    internal static EditionIdentifier CreateIsbn(
        Guid editionId,
        Guid scopeKey,
        string isbn)
    {
        if (editionId == Guid.Empty || isbn is null)
        {
            throw new ArgumentException("Edition identifier is invalid.");
        }

        string value = CatalogIsbn.CanonicalizeRequired(isbn);
        EditionIdentifierType type = value.Length == 10
            ? EditionIdentifierType.Isbn10
            : EditionIdentifierType.Isbn13;

        return new EditionIdentifier
        {
            EditionId = editionId,
            ScopeKey = scopeKey,
            Type = type,
            Value = value,
        };
    }

    internal static EditionIdentifier? CreateOptionalIsbn(
        Guid editionId,
        Guid scopeKey,
        string? isbn)
    {
        string? canonical = CatalogIsbn.CanonicalizeOptional(isbn);
        if (canonical is null)
        {
            return null;
        }

        return CreateIsbn(editionId, scopeKey, canonical);
    }

}

internal enum EditionIdentifierType
{
    Isbn10,
    Isbn13,
}
