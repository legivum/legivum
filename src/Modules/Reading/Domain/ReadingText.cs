using System.Text;

namespace Legivum.Modules.Reading.Domain;

internal static class ReadingText
{
    internal static string RequiredSingleLine(
        string? value,
        int maximumScalarCount,
        string parameterName)
    {
        if (value is null || value.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Reading text is invalid.", parameterName);
        }

        string canonical = value.Trim();
        int scalarCount = canonical.EnumerateRunes().Count();
        if (scalarCount is 0 || scalarCount > maximumScalarCount)
        {
            throw new ArgumentException("Reading text is invalid.", parameterName);
        }

        return canonical;
    }

    internal static string? OptionalPlainText(
        string? value,
        int maximumScalarCount,
        string parameterName)
    {
        if (value is null)
        {
            return null;
        }
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Reading text is invalid.", parameterName);
        }

        string canonical = value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
        if (canonical.Length == 0)
        {
            return null;
        }
        if (canonical.EnumerateRunes().Count() > maximumScalarCount)
        {
            throw new ArgumentException("Reading text is invalid.", parameterName);
        }
        return canonical;
    }
}
