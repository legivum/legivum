namespace Legivum.Modules.Intake.Features;

// Books from before 2007 carry a ten-digit number; its thirteen-digit form
// starts with 978. Numbers starting with 979 have no shorter form.
internal static class BookIsbn
{
    internal static bool AreSame(string left, string right) =>
        string.Equals(Key(left), Key(right), StringComparison.Ordinal);

    /// <summary>The part both forms share, for canonical ISBNs.</summary>
    internal static string Key(string canonicalIsbn) => canonicalIsbn.Length switch
    {
        10 => "978" + canonicalIsbn[..9],
        13 => canonicalIsbn[..12],
        _ => canonicalIsbn,
    };
}
