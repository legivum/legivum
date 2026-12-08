namespace Legivum.Modules.Media.Domain;

// A generated cover chosen instead of (or behind) a photo: a layout style and
// one of the cloth colours, written "style:colour" (for example "band:3").
// The web client draws it; the server only accepts the known vocabulary.
internal static class CoverDesign
{
    internal const int MaximumLength = 16;
    internal const int ColorCount = 16;
    internal static readonly IReadOnlyList<string> Styles = ["classic", "band", "rules", "minimal"];

    internal const string CheckSql =
        "design IS NULL OR design ~ '^(classic|band|rules|minimal):([0-9]|1[0-5])$'";

    internal static bool IsValid(string? design)
    {
        if (design is null)
        {
            return true;
        }
        int separator = design.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || design.Length > MaximumLength)
        {
            return false;
        }
        string color = design[(separator + 1)..];
        return Styles.Contains(design[..separator], StringComparer.Ordinal) &&
            color.Length is 1 or 2 &&
            color.All(char.IsAsciiDigit) &&
            (color.Length == 1 || color[0] != '0') &&
            int.Parse(color, System.Globalization.CultureInfo.InvariantCulture) < ColorCount;
    }
}
