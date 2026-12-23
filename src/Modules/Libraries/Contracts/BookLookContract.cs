namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryBookKey(Guid LibraryId, Guid CatalogEntryId);

// How a library's books look (owned by Media): the generated cover it chose and
// the width of a photographed spine, as a share of its height. Callers pass keys
// they have already authorized; books with neither are absent.
public sealed record LibraryBookLook(string? CoverDesign, double? SpineAspect);

public interface ILibraryBookLookReader
{
    Task<IReadOnlyDictionary<LibraryBookKey, LibraryBookLook>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken);
}

internal sealed class NoLibraryBookLooks : ILibraryBookLookReader
{
    public Task<IReadOnlyDictionary<LibraryBookKey, LibraryBookLook>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<LibraryBookKey, LibraryBookLook>>(
            new Dictionary<LibraryBookKey, LibraryBookLook>());
}
