namespace Legivum.Modules.Libraries.Domain;

internal sealed class Library
{
    private const int MaximumNameLength = 120;
    private const int MaximumDescriptionLength = 2_000;

    private Library()
    {
    }

    internal Guid Id { get; private set; }

    internal string Name { get; private set; } = string.Empty;

    internal string? Description { get; private set; }

    internal bool IsVisibleOnProfile { get; private set; }

    internal Guid CreatedByAccountId { get; private set; }

    internal Guid CreationRequestId { get; private set; }

    // Set when the library was made by copying the books of a phone: the proof
    // that what the copying added may be taken back for good.
    internal Guid? PhoneCopyId { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static Library Create(
        string name,
        string? description,
        Guid createdByAccountId,
        Guid creationRequestId,
        DateTimeOffset now,
        bool isVisibleOnProfile = false,
        Guid? phoneCopyId = null)
    {
        if (createdByAccountId == Guid.Empty || creationRequestId == Guid.Empty || phoneCopyId == Guid.Empty)
        {
            throw new ArgumentException("Library creation identity is invalid.");
        }
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }

        string canonicalName = CanonicalizeName(name);
        string? canonicalDescription = CanonicalizeDescription(description);

        return new Library
        {
            Id = Guid.CreateVersion7(),
            Name = canonicalName,
            Description = canonicalDescription,
            IsVisibleOnProfile = isVisibleOnProfile,
            CreatedByAccountId = createdByAccountId,
            CreationRequestId = creationRequestId,
            PhoneCopyId = phoneCopyId,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static string CanonicalizeName(string? name)
    {
        if (name is null || name.IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Library name is invalid.", nameof(name));
        }

        string canonicalName = name.Trim();
        if (!UnicodeScalarLength.IsBetween(canonicalName, 1, MaximumNameLength))
        {
            throw new ArgumentException("Library name is invalid.", nameof(name));
        }

        return canonicalName;
    }

    private static string? CanonicalizeDescription(string? description)
    {
        if (description is null || description.Length == 0)
        {
            return null;
        }
        if (description.Contains('\0', StringComparison.Ordinal) ||
            !UnicodeScalarLength.IsBetween(description, 1, MaximumDescriptionLength))
        {
            throw new ArgumentException("Library description is invalid.", nameof(description));
        }

        return description;
    }
}
