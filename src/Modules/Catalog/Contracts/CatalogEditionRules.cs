using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Catalog;

internal static class CatalogEditionRules
{
    internal static void Validate(
        CatalogEditionFormat format,
        int? pageCount,
        int? durationSeconds,
        int? publicationYear,
        int? editionNumber)
    {
        if (!Enum.IsDefined(format))
        {
            throw new ArgumentOutOfRangeException(nameof(format));
        }
        if (pageCount is <= 0 or > 10_000_000 ||
            durationSeconds is <= 0 or > 10_000_000 ||
            publicationYear is <= 0 or > 9999 ||
            editionNumber is <= 0 or > 1_000_000 ||
            (format is not CatalogEditionFormat.Audiobook && durationSeconds is not null))
        {
            throw new ArgumentException("Edition values are invalid.");
        }
    }
}
