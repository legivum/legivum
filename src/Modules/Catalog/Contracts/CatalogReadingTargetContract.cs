namespace Legivum.Modules.Catalog.Contracts;

public enum CatalogReadingTargetKind
{
    LibraryCatalogEntry = 1,
    SharedEdition = 2,
}

public sealed record CatalogReadingTargetQuery(
    CatalogReadingTargetKind Kind,
    Guid TargetId);

public sealed record CatalogReadingTarget(
    Guid WorkId,
    Guid EditionId,
    Guid? LibraryId,
    string Title,
    IReadOnlyList<string> Authors);

public interface ICatalogReadingTargetReader
{
    Task<CatalogReadingTarget?> ReadAsync(
        CatalogReadingTargetQuery query,
        CancellationToken cancellationToken);
}
