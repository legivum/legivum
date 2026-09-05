namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class OpenLibraryOptions
{
    internal const string SectionName = "Intake:OpenLibrary";

    public bool Enabled { get; init; } = true;
    public string? Contact { get; init; }

    internal static bool HasValidContact(OpenLibraryOptions options) =>
        string.IsNullOrWhiteSpace(options.Contact) ||
        IsValidContact(options.Contact);

    internal static bool IsValidContact(string contact) =>
        contact.Length <= 200 &&
        contact.IndexOfAny('\r', '\n', '\0') < 0 &&
        Uri.TryCreate(contact, UriKind.Absolute, out Uri? uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == "mailto");
}
