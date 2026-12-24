using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Domain;

/// <summary>What is known about one copy itself, checked and trimmed.</summary>
internal sealed record CopyDetails
{
    private const int MaximumConditionLength = 120;
    private const int MaximumAcquisitionSourceLength = 200;
    private const int MaximumNoteLength = 2_000;

    internal static CopyDetails Empty { get; } = new();

    internal CopyBinding? Binding { get; private init; }
    internal string? Condition { get; private init; }
    internal DateOnly? AcquiredOn { get; private init; }
    internal string? AcquisitionSource { get; private init; }
    internal string? Note { get; private init; }

    internal static CopyDetails Create(
        string? binding,
        string? condition,
        DateOnly? acquiredOn,
        string? acquisitionSource,
        string? note) =>
        new()
        {
            Binding = ParseBinding(binding),
            Condition = CanonicalizeSingleLine(
                condition,
                MaximumConditionLength,
                nameof(condition)),
            AcquiredOn = acquiredOn,
            AcquisitionSource = CanonicalizeSingleLine(
                acquisitionSource,
                MaximumAcquisitionSourceLength,
                nameof(acquisitionSource)),
            Note = CanonicalizeNote(note),
        };

    private static CopyBinding? ParseBinding(string? value) => value switch
    {
        null or "" => null,
        nameof(CopyBinding.Paperback) => CopyBinding.Paperback,
        nameof(CopyBinding.Hardcover) => CopyBinding.Hardcover,
        nameof(CopyBinding.HardcoverWithJacket) => CopyBinding.HardcoverWithJacket,
        nameof(CopyBinding.Leather) => CopyBinding.Leather,
        nameof(CopyBinding.Spiral) => CopyBinding.Spiral,
        _ => throw new ArgumentException("Copy binding is invalid.", nameof(value)),
    };

    private static string? CanonicalizeSingleLine(
        string? value,
        int maximumLength,
        string parameterName)
    {
        if (value is null || value.Length == 0)
        {
            return null;
        }
        string canonical = value.Trim();
        if (canonical.Length == 0)
        {
            return null;
        }
        if (canonical.IndexOfAny('\r', '\n', '\0') >= 0 ||
            !UnicodeScalarLength.IsBetween(canonical, 1, maximumLength))
        {
            throw new ArgumentException("Copy metadata is invalid.", parameterName);
        }
        return canonical;
    }

    private static string? CanonicalizeNote(string? value)
    {
        if (value is null || value.Length == 0)
        {
            return null;
        }
        if (value.Contains('\0', StringComparison.Ordinal) ||
            !UnicodeScalarLength.IsBetween(value, 1, MaximumNoteLength))
        {
            throw new ArgumentException("Copy note is invalid.", nameof(value));
        }
        return value;
    }
}

// Stored by name.
internal enum CopyBinding
{
    Paperback,
    Hardcover,
    HardcoverWithJacket,
    Leather,
    Spiral,
}
