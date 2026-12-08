using System.Text;
using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Libraries.Features.Search;

internal enum MetadataSuggestionKind
{
    Authors = 1,
    Translators = 2,
    Publishers = 3,
}

internal sealed record MetadataSuggestionQuery(
    MetadataSuggestionKind Kind,
    string Value)
{
    internal const int MaximumQueryScalarCount = 100;
    internal const int Limit = 8;

    internal string Pattern => EscapeLike(SearchKey.Fold(Value)) + "%";

    internal static bool TryCreate(
        string? kind,
        string? query,
        out MetadataSuggestionQuery? result)
    {
        result = null;
        string value = query?.Trim() ?? string.Empty;
        if (value.EnumerateRunes().Count() is < 2 or > MaximumQueryScalarCount ||
            value.IndexOfAny('\r', '\n', '\0') >= 0 ||
            !Enum.TryParse(kind, ignoreCase: true, out MetadataSuggestionKind parsed) ||
            !string.Equals(parsed.ToString(), kind, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        result = new MetadataSuggestionQuery(parsed, value);
        return true;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
