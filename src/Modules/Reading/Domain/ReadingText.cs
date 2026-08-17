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
}
