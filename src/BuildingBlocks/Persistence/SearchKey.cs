using System.Text;

namespace Legivum.BuildingBlocks.Persistence;

/// <summary>
/// The form that stored search columns and search queries share: case and
/// accents do not matter. Turkish dotted and dotless i (I, ı, İ, i) all fold to
/// "i", and accented Latin letters fold to their base letter, so "İnce",
/// "KIRMIZI" and "Kucuk" find "ince", "Kırmızı" and "Küçük". The SQL and .NET
/// forms are built from one table and must stay equivalent.
/// </summary>
public static class SearchKey
{
    // Each character on the left becomes the one at the same position on the
    // right. Upper and lower case are both listed so the fold does not depend
    // on the database collation's lower().
    private const string From =
        "İIıÇçĞğÖöŞşÜüÂâÎîÛû" +
        "ÁáÀàÄäÃãÅåÉéÈèÊêËëÍíÌìÏïÓóÒòÔôÕõÚúÙùÑñ";

    private const string To =
        "iiiccggoossuuaaiiuu" +
        "aaaaaaaaaaeeeeeeeeiiiiiioooooooouuuunn";

    /// <summary>The SQL expression that folds <paramref name="column"/>.</summary>
    public static string Sql(string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        return $"lower(translate({column}, '{From}', '{To}'))";
    }

    /// <summary>Folds a query value the same way <see cref="Sql"/> folds a column.</summary>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        // A query typed with combining accents ("u" + U+0308) matches the
        // composed text stored from forms.
        string composed = value.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(composed.Length);
        foreach (char character in composed)
        {
            int index = From.IndexOf(character, StringComparison.Ordinal);
            builder.Append(index < 0 ? character : To[index]);
        }
        return builder.ToString().ToLowerInvariant();
    }
}
