namespace Legivum.Modules.Catalog.Domain;

internal sealed class LibraryEditionBinding
{
    private LibraryEditionBinding()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid EditionId { get; private set; }
    internal Guid EditionScopeKey { get; private set; }
    internal string EditionFormat { get; private set; } = string.Empty;
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static LibraryEditionBinding Create(
        Guid libraryId,
        Edition edition,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(edition);
        if (libraryId == Guid.Empty ||
            (edition.Scope == CatalogScope.Library && edition.ScopeKey != libraryId))
        {
            throw new ArgumentException("Library edition scope is invalid.", nameof(libraryId));
        }
        CatalogGuard.Utc(now);

        return new LibraryEditionBinding
        {
            Id = Guid.CreateVersion7(),
            LibraryId = libraryId,
            EditionId = edition.Id,
            EditionScopeKey = edition.ScopeKey,
            EditionFormat = edition.Format,
            Revision = 1,
            CreatedAt = now,
        };
    }

    internal bool TryAdvanceRevision(long expectedRevision)
    {
        if (expectedRevision <= 0 || Revision != expectedRevision)
        {
            return false;
        }

        Revision++;
        return true;
    }
}
