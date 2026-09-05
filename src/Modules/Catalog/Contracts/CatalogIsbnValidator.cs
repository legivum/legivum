namespace Legivum.Modules.Catalog.Contracts;

public static class CatalogIsbnValidator
{
    public static bool TryCanonicalize(string? isbn, out string canonicalIsbn)
    {
        try
        {
            canonicalIsbn = CatalogIsbn.CanonicalizeRequired(isbn!);
            return true;
        }
        catch (ArgumentException)
        {
            canonicalIsbn = string.Empty;
            return false;
        }
    }
}
