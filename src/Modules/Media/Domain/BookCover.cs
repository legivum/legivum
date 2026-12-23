using Legivum.Modules.Media.Contracts;

namespace Legivum.Modules.Media.Domain;

internal sealed class BookCover
{
    private BookCover() { }

    internal Guid LibraryId { get; private set; }
    internal Guid CatalogEntryId { get; private set; }
    internal long Revision { get; private set; }
    internal Guid? ObjectId { get; private set; }
    internal Guid? SpineObjectId { get; private set; }
    internal string? Design { get; private set; }

    internal static BookCover Create(Guid libraryId, Guid catalogEntryId)
    {
        if (libraryId == Guid.Empty || catalogEntryId == Guid.Empty)
        {
            throw new ArgumentException("The book cover identity is invalid.");
        }
        return new BookCover { LibraryId = libraryId, CatalogEntryId = catalogEntryId };
    }

    internal Guid? ObjectOf(CoverSide side) => side == CoverSide.Spine ? SpineObjectId : ObjectId;

    internal bool TryReplace(long expectedRevision, CoverSide side, Guid? objectId)
    {
        if (expectedRevision < 0 || objectId == Guid.Empty)
        {
            throw new ArgumentException("The book cover mutation is invalid.");
        }
        if (Revision != expectedRevision)
        {
            return false;
        }
        Revision = checked(Revision + 1);
        if (side == CoverSide.Spine)
        {
            SpineObjectId = objectId;
        }
        else
        {
            ObjectId = objectId;
        }
        return true;
    }

    internal bool TrySetDesign(long expectedRevision, string? design)
    {
        if (expectedRevision < 0 || !CoverDesign.IsValid(design))
        {
            throw new ArgumentException("The book cover design is invalid.");
        }
        if (Revision != expectedRevision)
        {
            return false;
        }
        Revision = checked(Revision + 1);
        Design = design;
        return true;
    }
}
