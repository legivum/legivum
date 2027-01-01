namespace Legivum.Modules.Catalog.Contracts;

// A book as StageManualDraft made it.
public sealed record CatalogAddedDraft(
    Guid CatalogEntryId,
    Guid EditionId,
    Guid WorkId);

public enum CatalogDraftUse
{
    Unchanged,
    // Title, authors or anything else about the book was edited.
    Edited,
    // Another edition, another library or the shared catalogue builds on it.
    InUse,
    Missing,
}

/// <summary>
/// Takes back books of one library that nobody has touched since they were
/// added. The caller owns the transaction.
/// </summary>
public interface ICatalogDraftRemover
{
    // By catalog entry.
    Task<IReadOnlyDictionary<Guid, CatalogDraftUse>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<CatalogAddedDraft> drafts,
        CancellationToken cancellationToken);

    // False when one of them is no longer as it was added. The caller must then
    // roll back.
    Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<CatalogAddedDraft> drafts,
        CancellationToken cancellationToken);
}
