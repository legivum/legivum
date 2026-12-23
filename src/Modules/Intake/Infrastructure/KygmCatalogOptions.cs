namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class KygmCatalogOptions
{
    internal const string SectionName = "Intake:KygmCatalog";

    // The catalogue put a human verification page in front of its search in
    // 2026, so asking it only delays every lookup. Enable it again if the
    // operator grants automated access.
    public bool Enabled { get; init; }
}
