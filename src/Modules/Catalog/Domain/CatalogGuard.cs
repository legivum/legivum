namespace Legivum.Modules.Catalog.Domain;

internal static class CatalogGuard
{
    internal static void Utc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(value));
        }
    }
}
