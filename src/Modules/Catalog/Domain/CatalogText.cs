using System.Text;

namespace Legivum.Modules.Catalog.Domain;

internal static class CatalogText
{
    internal static string RequiredSingleLine(string? value, int maximum, string parameterName)
    {
        if (value is null || value.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Catalog text is invalid.", parameterName);
        }

        string canonical = value.Trim();
        int length = 0;
        foreach (Rune _ in canonical.EnumerateRunes())
        {
            length++;
        }
        if (length is 0 || length > maximum)
        {
            throw new ArgumentException("Catalog text is invalid.", parameterName);
        }

        return canonical;
    }

    internal static string? OptionalSingleLine(string? value, int maximum, string parameterName)
    {
        if (value?.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Catalog text is invalid.", parameterName);
        }
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return RequiredSingleLine(value, maximum, parameterName);
    }
}
