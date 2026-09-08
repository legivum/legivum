using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Domain;

internal sealed class Copy
{
    private const int MaximumConditionLength = 120;
    private const int MaximumAcquisitionSourceLength = 200;
    private const int MaximumNoteLength = 2_000;

    private Copy()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid CatalogEntryId { get; private set; }
    internal string CatalogFormat { get; private set; } = string.Empty;
    internal Guid CreatedByAccountId { get; private set; }
    internal Guid CreationRequestId { get; private set; }
    internal byte[] RequestFingerprint { get; private set; } = [];
    internal CopyMedium Medium { get; private set; }
    internal CopyState State { get; private set; }
    internal Guid? LocationId { get; private set; }
    internal string? Condition { get; private set; }
    internal DateOnly? AcquiredOn { get; private set; }
    internal string? AcquisitionSource { get; private set; }
    internal string? Note { get; private set; }
    internal bool HideFromPublic { get; private set; }
    internal DateTimeOffset? ArchivedAt { get; private set; }
    internal Guid? ArchivedByAccountId { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static Copy Create(
        Guid libraryId,
        CatalogLibraryEditionId catalogEntryId,
        CatalogEditionFormat catalogFormat,
        Guid createdByAccountId,
        Guid creationRequestId,
        ReadOnlySpan<byte> requestFingerprint,
        CopyMedium medium,
        DateTimeOffset now,
        bool hideFromPublic = false,
        Guid? locationId = null)
    {
        if (libraryId == Guid.Empty ||
            catalogEntryId.Value == Guid.Empty ||
            createdByAccountId == Guid.Empty ||
            creationRequestId == Guid.Empty ||
            requestFingerprint.Length != 32 ||
            now.Offset != TimeSpan.Zero ||
            !IsCompatible(catalogFormat, medium) ||
            !IsLocationCompatible(locationId, medium))
        {
            throw new ArgumentException("Copy values are invalid.");
        }

        return new Copy
        {
            Id = Guid.CreateVersion7(),
            LibraryId = libraryId,
            CatalogEntryId = catalogEntryId.Value,
            CatalogFormat = catalogFormat.ToString(),
            CreatedByAccountId = createdByAccountId,
            CreationRequestId = creationRequestId,
            RequestFingerprint = requestFingerprint.ToArray(),
            Medium = medium,
            State = CopyState.Active,
            // The initial placement is the copy's location baseline. A move
            // history row is intentionally not emitted here: CopyLocationHistory
            // requires revision >= 2, and creation stays at revision 1.
            LocationId = locationId,
            HideFromPublic = hideFromPublic,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    // A physical location can only describe a physical copy. A digital copy
    // must never carry a shelf/room assignment.
    private static bool IsLocationCompatible(Guid? locationId, CopyMedium medium) =>
        locationId switch
        {
            null => true,
            Guid value => value != Guid.Empty && medium == CopyMedium.Physical,
        };

    internal bool UpdateDetails(
        Guid? locationId,
        string? condition,
        DateOnly? acquiredOn,
        string? acquisitionSource,
        string? note,
        bool hideFromPublic,
        DateTimeOffset now)
    {
        EnsureActive();
        EnsureUtcAfterCurrent(now);
        string? canonicalCondition = CanonicalizeSingleLine(
            condition,
            MaximumConditionLength,
            nameof(condition));
        string? canonicalSource = CanonicalizeSingleLine(
            acquisitionSource,
            MaximumAcquisitionSourceLength,
            nameof(acquisitionSource));
        string? canonicalNote = CanonicalizeNote(note);

        bool locationChanged = LocationId != locationId;
        if (!locationChanged &&
            string.Equals(Condition, canonicalCondition, StringComparison.Ordinal) &&
            AcquiredOn == acquiredOn &&
            string.Equals(AcquisitionSource, canonicalSource, StringComparison.Ordinal) &&
            string.Equals(Note, canonicalNote, StringComparison.Ordinal) &&
            HideFromPublic == hideFromPublic)
        {
            return false;
        }

        LocationId = locationId;
        Condition = canonicalCondition;
        AcquiredOn = acquiredOn;
        AcquisitionSource = canonicalSource;
        Note = canonicalNote;
        HideFromPublic = hideFromPublic;
        AdvanceRevision(now);
        return locationChanged;
    }

    internal void Archive(Guid actorId, DateTimeOffset now)
    {
        EnsureActive();
        if (actorId == Guid.Empty)
        {
            throw new ArgumentException("Archive actor is invalid.", nameof(actorId));
        }
        EnsureUtcAfterCurrent(now);
        State = CopyState.Archived;
        ArchivedAt = now;
        ArchivedByAccountId = actorId;
        AdvanceRevision(now);
    }

    internal void Restore(DateTimeOffset now)
    {
        if (State != CopyState.Archived)
        {
            throw new InvalidOperationException("Only an archived copy can be restored.");
        }
        EnsureUtcAfterCurrent(now);
        State = CopyState.Active;
        ArchivedAt = null;
        ArchivedByAccountId = null;
        AdvanceRevision(now);
    }

    private void EnsureActive()
    {
        if (State != CopyState.Active)
        {
            throw new InvalidOperationException("The copy is not active.");
        }
    }

    private void EnsureUtcAfterCurrent(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now < UpdatedAt)
        {
            throw new ArgumentException("Timestamp is invalid.", nameof(now));
        }
    }

    private void AdvanceRevision(DateTimeOffset now)
    {
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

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

    private static bool IsCompatible(CatalogEditionFormat format, CopyMedium medium) =>
        format switch
        {
            CatalogEditionFormat.Print => medium == CopyMedium.Physical,
            CatalogEditionFormat.EBook => medium == CopyMedium.Digital,
            CatalogEditionFormat.Audiobook => medium is CopyMedium.Physical or CopyMedium.Digital,
            _ => false,
        };
}

internal enum CopyMedium
{
    Physical,
    Digital,
}

internal enum CopyState
{
    Active,
    Archived,
}
