using System.Collections.Immutable;
using System.Text;

namespace Legivum.Modules.Catalog.Contracts;

public enum SharedCatalogSearchKind
{
    TitlePrefix = 1,
    Isbn = 2,
}

public sealed record SharedCatalogEditionSearchQuery
{
    public const int DefaultLimit = 10;
    public const int MaximumLimit = 20;
    public const int MaximumQueryScalarCount = 100;

    private SharedCatalogEditionSearchQuery(
        string value,
        SharedCatalogSearchKind kind,
        int limit)
    {
        Value = value;
        Kind = kind;
        Limit = limit;
    }

    public string Value { get; }
    public SharedCatalogSearchKind Kind { get; }
    public int Limit { get; }

    public static SharedCatalogEditionSearchQuery Create(
        string? query,
        int limit = DefaultLimit)
    {
        if (limit is < 1 or > MaximumLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        string value = query?.Trim() ?? string.Empty;
        int scalarCount = value.EnumerateRunes().Count();
        if (scalarCount is < 2 or > MaximumQueryScalarCount ||
            value.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException(
                "Shared catalog search query is invalid.",
                nameof(query));
        }

        try
        {
            string canonicalIsbn = CatalogIsbn.CanonicalizeRequired(value);
            return new SharedCatalogEditionSearchQuery(
                canonicalIsbn,
                SharedCatalogSearchKind.Isbn,
                limit);
        }
        catch (ArgumentException)
        {
            return new SharedCatalogEditionSearchQuery(
                value,
                SharedCatalogSearchKind.TitlePrefix,
                limit);
        }
    }
}

public sealed record SharedCatalogEditionSearchItem(
    Guid SharedEditionId,
    Guid WorkId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format,
    ImmutableArray<string> Authors,
    ImmutableArray<string> Translators);

public sealed record SharedCatalogEditionSearchResponse(
    IReadOnlyList<SharedCatalogEditionSearchItem> Items);

public interface ISharedCatalogEditionSearchReader
{
    Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
        SharedCatalogEditionSearchQuery query,
        CancellationToken cancellationToken);
}
