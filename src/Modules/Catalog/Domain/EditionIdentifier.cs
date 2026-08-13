namespace Legivum.Modules.Catalog.Domain;

internal sealed class EditionIdentifier
{
    private EditionIdentifier()
    {
    }

    internal Guid EditionId { get; private set; }
    internal Guid ScopeKey { get; private set; }
    internal EditionIdentifierType Type { get; private set; }
    internal string Value { get; private set; } = string.Empty;

    internal static EditionIdentifier CreateIsbn(
        Guid editionId,
        Guid scopeKey,
        string isbn)
    {
        if (editionId == Guid.Empty || isbn is null)
        {
            throw new ArgumentException("Edition identifier is invalid.");
        }

        string value = isbn.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        EditionIdentifierType type = value.Length switch
        {
            10 when IsValidIsbn10(value) => EditionIdentifierType.Isbn10,
            13 when IsValidIsbn13(value) => EditionIdentifierType.Isbn13,
            _ => throw new ArgumentException("ISBN is invalid.", nameof(isbn)),
        };

        return new EditionIdentifier
        {
            EditionId = editionId,
            ScopeKey = scopeKey,
            Type = type,
            Value = value,
        };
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

internal enum EditionIdentifierType
{
    Isbn10,
    Isbn13,
}
