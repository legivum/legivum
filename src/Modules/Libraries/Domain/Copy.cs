using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Domain;

internal sealed class Copy
{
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
    internal CopyBinding? Binding { get; private set; }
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
        Guid? locationId = null,
        CopyDetails? details = null)
    {
        details ??= CopyDetails.Empty;
        if (libraryId == Guid.Empty ||
            catalogEntryId.Value == Guid.Empty ||
            createdByAccountId == Guid.Empty ||
            creationRequestId == Guid.Empty ||
            requestFingerprint.Length != 32 ||
            now.Offset != TimeSpan.Zero ||
            !IsCompatible(catalogFormat, medium) ||
            !IsLocationCompatible(locationId, medium) ||
            !IsBindingCompatible(details.Binding, catalogFormat.ToString()))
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
            Binding = details.Binding,
            Condition = details.Condition,
            AcquiredOn = details.AcquiredOn,
            AcquisitionSource = details.AcquisitionSource,
            Note = details.Note,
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

    // Only a printed book is bound.
    private static bool IsBindingCompatible(CopyBinding? binding, string catalogFormat) =>
        binding is null || catalogFormat == nameof(CatalogEditionFormat.Print);

    internal bool UpdateDetails(
        Guid? locationId,
        CopyDetails details,
        bool hideFromPublic,
        DateTimeOffset now)
    {
        EnsureActive();
        EnsureUtcAfterCurrent(now);
        if (!IsBindingCompatible(details.Binding, CatalogFormat))
        {
            throw new ArgumentException("Only a printed copy has a binding.", nameof(details));
        }

        bool locationChanged = LocationId != locationId;
        if (!locationChanged &&
            Binding == details.Binding &&
            string.Equals(Condition, details.Condition, StringComparison.Ordinal) &&
            AcquiredOn == details.AcquiredOn &&
            string.Equals(AcquisitionSource, details.AcquisitionSource, StringComparison.Ordinal) &&
            string.Equals(Note, details.Note, StringComparison.Ordinal) &&
            HideFromPublic == hideFromPublic)
        {
            return false;
        }

        LocationId = locationId;
        Binding = details.Binding;
        Condition = details.Condition;
        AcquiredOn = details.AcquiredOn;
        AcquisitionSource = details.AcquisitionSource;
        Note = details.Note;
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
