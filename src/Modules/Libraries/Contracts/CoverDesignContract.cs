namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryBookKey(Guid LibraryId, Guid CatalogEntryId);

// The generated cover a library chose for its books (owned by Media). Callers
// pass keys they have already authorized; books without a choice are absent.
public interface ILibraryCoverDesignReader
{
    Task<IReadOnlyDictionary<LibraryBookKey, string>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken);
}

internal sealed class NoLibraryCoverDesigns : ILibraryCoverDesignReader
{
    public Task<IReadOnlyDictionary<LibraryBookKey, string>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<LibraryBookKey, string>>(
            new Dictionary<LibraryBookKey, string>());
}
