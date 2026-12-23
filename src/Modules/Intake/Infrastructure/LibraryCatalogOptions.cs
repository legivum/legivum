namespace Legivum.Modules.Intake.Infrastructure;

// A library catalogue that publishes a Z39.50 service for other clients. Off
// until the instance's administrator names one, so installations do not all
// lean on the same library by default.
internal sealed class LibraryCatalogOptions
{
    internal const string SectionName = "Intake:LibraryCatalog";

    public string? Name { get; init; }
    public string? Host { get; init; }
    public int Port { get; init; } = 210;
    public string? Database { get; init; }

    internal bool IsConfigured => !string.IsNullOrWhiteSpace(Host);

    internal static bool IsValid(LibraryCatalogOptions options) =>
        !options.IsConfigured ||
        (Uri.CheckHostName(options.Host!.Trim()) is not UriHostNameType.Unknown &&
            options.Port is >= 1 and <= 65_535 &&
            IsText(options.Database, 100) &&
            IsText(options.Name, 100));

    private static bool IsText(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maximumLength &&
        !value.Any(char.IsControl);
}
