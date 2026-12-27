using System.Collections.Immutable;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogBookProjectionReader(LegivumDbContext database)
    : ICatalogBookProjectionReader
{
    public async Task<IReadOnlyList<CatalogBookProjection>> ReadAsync(
        CatalogProjectionQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        Guid[] entryIds = [.. query.CatalogEntryIds.Select(entryId => entryId.Value)];
        List<CatalogProjectionRow> rows = await CreateQuery(database, entryIds)
            .ToListAsync(cancellationToken);

        return Assemble(query, rows);
    }

    internal static IQueryable<CatalogProjectionRow> CreateQuery(
        LegivumDbContext database,
        IReadOnlyCollection<Guid> entryIds)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(entryIds);

        var books =
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking()
                on new
                {
                    EditionId = binding.EditionId,
                    ScopeKey = binding.EditionScopeKey,
                }
                equals new
                {
                    EditionId = edition.Id,
                    edition.ScopeKey,
                }
            join work in database.Set<Work>().AsNoTracking()
                on new
                {
                    WorkId = edition.WorkId,
                    edition.ScopeKey,
                }
                equals new
                {
                    WorkId = work.Id,
                    work.ScopeKey,
                }
            join identifierCandidate in database.Set<EditionIdentifier>().AsNoTracking()
                on new
                {
                    EditionId = edition.Id,
                    edition.ScopeKey,
                }
                equals new
                {
                    identifierCandidate.EditionId,
                    identifierCandidate.ScopeKey,
                }
                into identifiers
            from identifier in identifiers
                .OrderByDescending(value => value.Type == EditionIdentifierType.Isbn13)
                .ThenBy(value => value.Value)
                .Take(1)
                .DefaultIfEmpty()
            join promotionCandidate in database.Set<CatalogEditionPromotion>().AsNoTracking()
                on edition.Id equals promotionCandidate.LocalEditionId into promotions
            from promotion in promotions.DefaultIfEmpty()
            where entryIds.Contains(binding.Id)
            select new
            {
                CatalogEntryId = binding.Id,
                EditionId = edition.Id,
                WorkId = work.Id,
                PrintedTitle = (string?)edition.PrintedTitle,
                edition.Subtitle,
                Isbn = identifier == null ? null : identifier.Value,
                Format = (string?)edition.Format,
                Scope = (string?)edition.Scope.ToString(),
                SharedEditionId = edition.Scope == CatalogScope.Shared
                    ? edition.Id
                    : (Guid?)promotion.SharedEditionId,
                edition.PageCount,
                edition.DurationSeconds,
                edition.PublicationYear,
                edition.HeightMillimetres,
                Kind = CatalogProjectionRow.BookKind,
                CreditedAs = (string?)null,
                Position = -1,
            };

        var authors =
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking()
                on new
                {
                    EditionId = binding.EditionId,
                    ScopeKey = binding.EditionScopeKey,
                }
                equals new
                {
                    EditionId = edition.Id,
                    edition.ScopeKey,
                }
            join work in database.Set<Work>().AsNoTracking()
                on new
                {
                    WorkId = edition.WorkId,
                    edition.ScopeKey,
                }
                equals new
                {
                    WorkId = work.Id,
                    work.ScopeKey,
                }
            join contribution in database.Set<WorkContribution>().AsNoTracking()
                on new
                {
                    WorkId = work.Id,
                    work.ScopeKey,
                }
                equals new
                {
                    contribution.WorkId,
                    contribution.ScopeKey,
                }
            where entryIds.Contains(binding.Id) &&
                contribution.Role == ContributionRole.Author
            select new
            {
                CatalogEntryId = binding.Id,
                EditionId = edition.Id,
                WorkId = work.Id,
                PrintedTitle = (string?)null,
                Subtitle = (string?)null,
                Isbn = (string?)null,
                Format = (string?)null,
                Scope = (string?)null,
                SharedEditionId = (Guid?)null,
                PageCount = (int?)null,
                DurationSeconds = (int?)null,
                PublicationYear = (int?)null,
                HeightMillimetres = (int?)null,
                Kind = CatalogProjectionRow.Author,
                CreditedAs = (string?)contribution.CreditedAs,
                contribution.Position,
            };

        var translators =
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking()
                on new
                {
                    EditionId = binding.EditionId,
                    ScopeKey = binding.EditionScopeKey,
                }
                equals new
                {
                    EditionId = edition.Id,
                    edition.ScopeKey,
                }
            join work in database.Set<Work>().AsNoTracking()
                on new
                {
                    WorkId = edition.WorkId,
                    edition.ScopeKey,
                }
                equals new
                {
                    WorkId = work.Id,
                    work.ScopeKey,
                }
            join contribution in database.Set<EditionContribution>().AsNoTracking()
                on new
                {
                    EditionId = edition.Id,
                    edition.ScopeKey,
                }
                equals new
                {
                    contribution.EditionId,
                    contribution.ScopeKey,
                }
            where entryIds.Contains(binding.Id) &&
                contribution.Role == ContributionRole.Translator
            select new
            {
                CatalogEntryId = binding.Id,
                EditionId = edition.Id,
                WorkId = work.Id,
                PrintedTitle = (string?)null,
                Subtitle = (string?)null,
                Isbn = (string?)null,
                Format = (string?)null,
                Scope = (string?)null,
                SharedEditionId = (Guid?)null,
                PageCount = (int?)null,
                DurationSeconds = (int?)null,
                PublicationYear = (int?)null,
                HeightMillimetres = (int?)null,
                Kind = CatalogProjectionRow.Translator,
                CreditedAs = (string?)contribution.CreditedAs,
                contribution.Position,
            };

        return books
            .Concat(authors)
            .Concat(translators)
            .OrderBy(row => row.CatalogEntryId)
            .ThenBy(row => row.Kind)
            .ThenBy(row => row.Position)
            .Select(row => new CatalogProjectionRow(
                row.CatalogEntryId,
                row.EditionId,
                row.WorkId,
                row.PrintedTitle,
                row.Subtitle,
                row.Isbn,
                row.Format,
                row.Scope,
                row.SharedEditionId,
                row.Kind,
                row.CreditedAs,
                row.Position,
                row.PageCount,
                row.DurationSeconds,
                row.PublicationYear,
                row.HeightMillimetres));
    }

    internal static IReadOnlyList<CatalogBookProjection> Assemble(
        CatalogProjectionQuery query,
        IReadOnlyCollection<CatalogProjectionRow> rows)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(rows);

        ILookup<Guid, CatalogProjectionRow> rowsByEntry = rows.ToLookup(
            row => row.CatalogEntryId);
        var result = new List<CatalogBookProjection>(query.CatalogEntryIds.Length);

        foreach (CatalogLibraryEditionId requestedEntryId in query.CatalogEntryIds)
        {
            IEnumerable<CatalogProjectionRow> entryRows =
                rowsByEntry[requestedEntryId.Value];
            CatalogProjectionRow? book = entryRows.SingleOrDefault(
                row => row.Kind == CatalogProjectionRow.BookKind);
            if (book is null)
            {
                continue;
            }

            result.Add(new CatalogBookProjection(
                requestedEntryId,
                new CatalogEditionId(book.EditionId),
                new CatalogWorkId(book.WorkId),
                book.PrintedTitle ?? throw InvalidPersistedProjection(),
                book.Subtitle,
                book.Isbn,
                MapFormat(book.Format),
                MapScope(book.Scope),
                book.SharedEditionId is Guid sharedEditionId
                    ? new CatalogEditionId(sharedEditionId)
                    : null,
                ContributorNames(entryRows, CatalogProjectionRow.Author),
                ContributorNames(entryRows, CatalogProjectionRow.Translator),
                book.PageCount,
                book.DurationSeconds,
                book.PublicationYear,
                book.HeightMillimetres));
        }

        return result;
    }

    private static ImmutableArray<string> ContributorNames(
        IEnumerable<CatalogProjectionRow> rows,
        int kind) =>
        [
            .. rows
                .Where(row => row.Kind == kind)
                .OrderBy(row => row.Position)
                .Select(row => row.CreditedAs ?? throw InvalidPersistedProjection()),
        ];

    private static CatalogEditionFormat MapFormat(string? value) =>
        value switch
        {
            "Print" => CatalogEditionFormat.Print,
            "EBook" => CatalogEditionFormat.EBook,
            "Audiobook" => CatalogEditionFormat.Audiobook,
            _ => throw InvalidPersistedProjection(),
        };

    private static CatalogRecordScope MapScope(string? value) =>
        value switch
        {
            "Shared" => CatalogRecordScope.Shared,
            "Library" => CatalogRecordScope.Library,
            _ => throw InvalidPersistedProjection(),
        };

    private static InvalidOperationException InvalidPersistedProjection() =>
        new("Catalog projection data is invalid.");
}

internal sealed record CatalogProjectionRow(
    Guid CatalogEntryId,
    Guid EditionId,
    Guid WorkId,
    string? PrintedTitle,
    string? Subtitle,
    string? Isbn,
    string? Format,
    string? Scope,
    Guid? SharedEditionId,
    int Kind,
    string? CreditedAs,
    int Position,
    int? PageCount = null,
    int? DurationSeconds = null,
    int? PublicationYear = null,
    int? HeightMillimetres = null)
{
    internal const int BookKind = 0;
    internal const int Author = 1;
    internal const int Translator = 2;

    internal static CatalogProjectionRow Book(
        Guid catalogEntryId,
        Guid editionId,
        Guid workId,
        string printedTitle,
        string? subtitle,
        string? isbn,
        string format,
        string scope = "Library",
        Guid? sharedEditionId = null,
        int? pageCount = null,
        int? durationSeconds = null) =>
        new(
            catalogEntryId,
            editionId,
            workId,
            printedTitle,
            subtitle,
            isbn,
            format,
            scope,
            sharedEditionId,
            BookKind,
            null,
            -1,
            pageCount,
            durationSeconds);

    internal static CatalogProjectionRow Contributor(
        Guid catalogEntryId,
        int kind,
        string creditedAs,
        int position) =>
        new(
            catalogEntryId,
            Guid.Empty,
            Guid.Empty,
            null,
            null,
            null,
            null,
            null,
            null,
            kind,
            creditedAs,
            position);
}
