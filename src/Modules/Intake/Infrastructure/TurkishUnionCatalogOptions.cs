namespace Legivum.Modules.Intake.Infrastructure;

// ULAKBİM's union catalogue of Turkish libraries. Its operator allows lookups
// from Legivum as long as they are neither bulk nor intensive, so the source
// only asks about Turkish ISBNs and books that no other source knows.
internal sealed class TurkishUnionCatalogOptions
{
    internal const string SectionName = "Intake:TurkishUnionCatalog";

    public bool Enabled { get; init; } = true;
}
