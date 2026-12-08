namespace Legivum.BuildingBlocks.Persistence;

/// <summary>
/// The case-insensitive form that stored search columns and search queries
/// share. Turkish dotted and dotless i (I, ı, İ, i) all fold to "i", so
/// "İnce", "ince", "KIRMIZI" and "kırmızı" match regardless of how the text
/// or the query was typed. The SQL and .NET forms must stay equivalent.
/// </summary>
public static class SearchKey
{
    /// <summary>The SQL expression that folds <paramref name="column"/>.</summary>
    public static string Sql(string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        return $"lower(translate({column}, 'İIı', 'iii'))";
    }

    /// <summary>Folds a query value the same way <see cref="Sql"/> folds a column.</summary>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value
            .Replace('İ', 'i')
            .Replace('I', 'i')
            .Replace('ı', 'i')
            .ToLowerInvariant();
    }
}
