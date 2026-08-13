namespace Legivum.Modules.Catalog.Infrastructure;

internal static class CatalogConfigurationRules
{
    internal const string Scope =
        "(scope = 'Shared' AND owner_library_id IS NULL AND scope_key = '00000000-0000-0000-0000-000000000000'::uuid) OR " +
        "(scope = 'Library' AND owner_library_id IS NOT NULL AND scope_key = owner_library_id AND owner_library_id <> '00000000-0000-0000-0000-000000000000'::uuid)";

    internal const string Provenance = "provenance = 'Manual'";
    internal static string Language(string column) =>
        column + " IS NULL OR (char_length(" + column + ") BETWEEN 1 AND 35 AND " +
        column + " ~ '^[a-z]{2,8}(-[A-Z][a-z]{3})?(-([A-Z]{2}|[0-9]{3}))?$')";

    internal const string Isbn =
        "CASE WHEN type = 'Isbn10' AND value ~ '^[0-9]{9}[0-9X]$' THEN " +
        "(substring(value, 1, 1)::integer * 10 + substring(value, 2, 1)::integer * 9 + " +
        "substring(value, 3, 1)::integer * 8 + substring(value, 4, 1)::integer * 7 + " +
        "substring(value, 5, 1)::integer * 6 + substring(value, 6, 1)::integer * 5 + " +
        "substring(value, 7, 1)::integer * 4 + substring(value, 8, 1)::integer * 3 + " +
        "substring(value, 9, 1)::integer * 2 + CASE right(value, 1) WHEN 'X' THEN 10 ELSE right(value, 1)::integer END) % 11 = 0 " +
        "ELSE FALSE END OR CASE WHEN type = 'Isbn13' AND value ~ '^97[89][0-9]{10}$' THEN " +
        "(10 - (substring(value, 1, 1)::integer + substring(value, 2, 1)::integer * 3 + " +
        "substring(value, 3, 1)::integer + substring(value, 4, 1)::integer * 3 + " +
        "substring(value, 5, 1)::integer + substring(value, 6, 1)::integer * 3 + " +
        "substring(value, 7, 1)::integer + substring(value, 8, 1)::integer * 3 + " +
        "substring(value, 9, 1)::integer + substring(value, 10, 1)::integer * 3 + " +
        "substring(value, 11, 1)::integer + substring(value, 12, 1)::integer * 3) % 10) % 10 = right(value, 1)::integer " +
        "ELSE FALSE END";
}
