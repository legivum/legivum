namespace Legivum.Modules.Catalog;

internal static class CatalogIsbn
{
    internal static string? CanonicalizeOptional(string? isbn)
    {
        if (isbn?.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("ISBN is invalid.", nameof(isbn));
        }
        if (string.IsNullOrWhiteSpace(isbn))
        {
            return null;
        }

        return CanonicalizeRequired(isbn);
    }

    internal static string CanonicalizeRequired(string isbn)
    {
        ArgumentNullException.ThrowIfNull(isbn);
        string value = isbn.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        bool valid = value.Length switch
        {
            10 => IsValidIsbn10(value),
            13 => IsValidIsbn13(value),
            _ => false,
        };
        if (!valid)
        {
            throw new ArgumentException("ISBN is invalid.", nameof(isbn));
        }
        return value;
    }

    private static bool IsValidIsbn10(string value)
    {
        int total = 0;
        for (int index = 0; index < value.Length; index++)
        {
            int digit = index == 9 && value[index] == 'X'
                ? 10
                : value[index] is >= '0' and <= '9'
                    ? value[index] - '0'
                    : -1;
            if (digit < 0)
            {
                return false;
            }
            total += (10 - index) * digit;
        }
        return total % 11 == 0;
    }

    private static bool IsValidIsbn13(string value)
    {
        if ((!value.StartsWith("978", StringComparison.Ordinal) &&
             !value.StartsWith("979", StringComparison.Ordinal)) ||
            value.Any(character => character is < '0' or > '9'))
        {
            return false;
        }

        int total = 0;
        for (int index = 0; index < 12; index++)
        {
            total += (value[index] - '0') * (index % 2 == 0 ? 1 : 3);
        }
        return (10 - total % 10) % 10 == value[12] - '0';
    }
}
