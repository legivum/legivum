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
        DateTimeOffset now)
    {
        if (libraryId == Guid.Empty ||
            catalogEntryId.Value == Guid.Empty ||
            createdByAccountId == Guid.Empty ||
            creationRequestId == Guid.Empty ||
            requestFingerprint.Length != 32 ||
            now.Offset != TimeSpan.Zero ||
            !IsCompatible(catalogFormat, medium))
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
            CreatedAt = now,
            UpdatedAt = now,
        };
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
}
