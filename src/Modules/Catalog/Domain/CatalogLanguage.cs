namespace Legivum.Modules.Catalog.Domain;

internal static class CatalogLanguage
{
    internal static string? Canonicalize(string? value, string parameterName)
    {
        if (value?.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Language tag is invalid.", parameterName);
        }
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        string[] parts = trimmed.Split('-');
        bool valid = trimmed.Length <= 35 &&
            parts.Length is >= 1 and <= 3 &&
            parts[0].Length is >= 2 and <= 8 &&
            parts[0].All(char.IsAsciiLetter);
        int index = 1;
        bool hasScript = valid && index < parts.Length &&
            parts[index].Length == 4 && parts[index].All(char.IsAsciiLetter);
        if (hasScript)
        {
            index++;
        }
        bool hasRegion = valid && index < parts.Length && IsRegion(parts[index]);
        if (hasRegion)
        {
            index++;
        }
        if (!valid || index != parts.Length)
        {
            throw new ArgumentException("Language tag is invalid.", parameterName);
        }

        parts[0] = parts[0].ToLowerInvariant();
        index = 1;
        if (hasScript)
        {
            string script = parts[index];
            parts[index] = string.Concat(
                char.ToUpperInvariant(script[0]),
                script[1..].ToLowerInvariant());
            index++;
        }
        if (hasRegion)
        {
            parts[index] = parts[index].ToUpperInvariant();
        }
        return string.Join('-', parts);
    }

    private static bool IsRegion(string value) =>
        (value.Length == 2 && value.All(char.IsAsciiLetter)) ||
        (value.Length == 3 && value.All(char.IsAsciiDigit));
}
