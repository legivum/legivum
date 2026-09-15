namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class GoogleBooksGdataOptions
{
    internal const string SectionName = "Intake:GoogleBooksGdata";

    // The legacy GData Book Search feed is no longer a supported provider.
    // Keep the option for configuration compatibility, but never enable it implicitly.
    public bool Enabled { get; init; }
}
