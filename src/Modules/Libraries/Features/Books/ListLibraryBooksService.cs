using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class ListLibraryBooksService(
    LegivumDbContext database,
    ICatalogBookProjectionReader catalogReader,
    ILibraryBookLookReader bookLooks)
{
    internal async Task<ListLibraryBooksResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        int limit,
        BookCursor? cursor,
        BookListState state,
        CancellationToken cancellationToken)
    {
        CopyState copyState = state == BookListState.Archived
            ? CopyState.Archived
            : CopyState.Active;
        IQueryable<Copy> copies = database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && copy.State == copyState);
        if (cursor is { } position)
        {
            copies = copies.Where(copy =>
                copy.CreatedAt < position.CreatedAt ||
                (copy.CreatedAt == position.CreatedAt &&
                 copy.Id.CompareTo(position.CopyId) < 0));
        }

        IQueryable<LibraryMembership> membership = database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.LibraryId == libraryId &&
                membership.AccountId == accountId);
        MembershipBookPage? page = await membership
            .Select(membership => new MembershipBookPage(
                membership.Role,
                copies
                    .OrderByDescending(copy => copy.CreatedAt)
                    .ThenByDescending(copy => copy.Id)
                    .Select(copy => new BookCopyPageRow(
                        copy.Id,
                        copy.CatalogEntryId,
                        copy.Medium,
                        copy.State,
                        copy.HideFromPublic,
                        copy.Revision,
                        copy.CreatedAt))
                    .Take(limit + 1)
                    .ToArray()))
            .SingleOrDefaultAsync(cancellationToken);

        if (page is null)
        {
            return ListLibraryBooksResult.NotFound;
        }
        if (!LibraryBookAccessPolicy.CanList(page.Role))
        {
            return ListLibraryBooksResult.Forbidden;
        }

        List<BookCopyPageRow> rows = [.. page.Rows];
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        IReadOnlyDictionary<Guid, CatalogBookProjection> projections =
            await ReadCatalogAsync(rows, cancellationToken);
        IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks = await bookLooks.ReadAsync(
            [.. rows.Select(row => new LibraryBookKey(libraryId, row.CatalogEntryId)).Distinct()],
            cancellationToken);
        BookListItemResponse[] items =
        [
            .. rows.Select(row =>
            {
                if (!projections.TryGetValue(row.CatalogEntryId, out CatalogBookProjection? catalog))
                {
                    throw new InvalidOperationException(
                        "A catalog projection is missing for a library copy.");
                }
                LibraryBookLook? look = looks.GetValueOrDefault(new LibraryBookKey(libraryId, row.CatalogEntryId));
                return new BookListItemResponse(
                    row.CopyId,
                    row.CatalogEntryId,
                    catalog.WorkId.Value,
                    catalog.PrintedTitle,
                    catalog.Subtitle,
                    catalog.Isbn,
                    catalog.Format.ToString(),
                    row.Medium.ToString(),
                    catalog.Scope.ToString(),
                    catalog.SharedEditionId?.Value,
                    catalog.Authors,
                    catalog.Translators,
                    row.State.ToString(),
                    row.HideFromPublic,
                    LibraryBookAccessPolicy.CanAdd(page.Role),
                    row.Revision,
                    row.CreatedAt,
                    catalog.PageCount,
                    catalog.DurationSeconds,
                    look?.CoverDesign,
                    catalog.PublicationYear,
                    look?.SpineAspect);
            }),
        ];
        string? nextCursor = hasMore
            ? BookCursorCodec.Encode(new BookCursor(
                rows[^1].CreatedAt,
                rows[^1].CopyId))
            : null;
        return ListLibraryBooksResult.Found(new BookListResponse(items, nextCursor));
    }

    private async Task<IReadOnlyDictionary<Guid, CatalogBookProjection>> ReadCatalogAsync(
        List<BookCopyPageRow> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return new Dictionary<Guid, CatalogBookProjection>();
        }

        CatalogLibraryEditionId[] entryIds =
        [
            .. rows.Select(row => new CatalogLibraryEditionId(row.CatalogEntryId))
                .Distinct(),
        ];
        IReadOnlyList<CatalogBookProjection> projections = await catalogReader.ReadAsync(
            new CatalogProjectionQuery(entryIds),
            cancellationToken);
        return projections.ToDictionary(
            projection => projection.CatalogEntryId.Value);
    }
}

internal sealed record ListLibraryBooksResult(
    ListLibraryBooksStatus Status,
    BookListResponse? Response)
{
    internal static ListLibraryBooksResult NotFound { get; } =
        new(ListLibraryBooksStatus.NotFound, null);

    internal static ListLibraryBooksResult Forbidden { get; } =
        new(ListLibraryBooksStatus.Forbidden, null);

    internal static ListLibraryBooksResult Found(BookListResponse response) =>
        new(ListLibraryBooksStatus.Found, response);
}

internal enum ListLibraryBooksStatus
{
    Found,
    NotFound,
    Forbidden,
}

internal enum BookListState
{
    Active,
    Archived,
}

internal sealed record BookCopyPageRow(
    Guid CopyId,
    Guid CatalogEntryId,
    CopyMedium Medium,
    CopyState State,
    bool HideFromPublic,
    long Revision,
    DateTimeOffset CreatedAt);

internal sealed record MembershipBookPage(
    LibraryRole Role,
    BookCopyPageRow[] Rows);
