using System.Globalization;
using System.Text;

namespace Legivum.Management;

// Account names are chosen by members. Before they reach an operator's
// terminal, control, format and line-separator characters are shown as
// visible escapes, so a name cannot move the cursor, rewrite the screen,
// set the clipboard, or forge extra rows in a listing.
internal static class ConsoleText
{
    internal static string Escape(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var builder = new StringBuilder(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned)
            {
                builder.Append(CultureInfo.InvariantCulture, $"\\u{{{rune.Value:X4}}}");
            }
            else if (rune.Value == '\\')
            {
                builder.Append("\\\\");
            }
            else
            {
                builder.Append(rune.ToString());
            }
        }
        return builder.ToString();
    }
}
