using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Listing;

internal sealed class ListLibrariesService(LegivumDbContext database)
{
    internal async Task<LibraryListResponse> ListAsync(
        Guid accountId,
        int limit,
        LibraryCursor? cursor,
        CancellationToken cancellationToken)
    {
        var query = database
            .Set<LibraryMembership>()
            .AsNoTracking()
            .Join(
                database.Set<Library>().AsNoTracking(),
                membership => membership.LibraryId,
                library => library.Id,
                (membership, library) => new
                {
                    Membership = membership,
                    Library = library,
                })
            .Where(item => item.Membership.AccountId == accountId);

        if (cursor is { } position)
        {
            query = query.Where(item =>
                item.Membership.JoinedAt < position.JoinedAt ||
                (item.Membership.JoinedAt == position.JoinedAt &&
                 item.Library.Id.CompareTo(position.LibraryId) < 0));
        }

        List<LibraryListProjection> rows = await query
            .OrderByDescending(item => item.Membership.JoinedAt)
            .ThenByDescending(item => item.Library.Id)
            .Select(item => new LibraryListProjection(
                item.Library.Id,
                item.Library.Name,
                item.Library.Description,
                item.Library.IsVisibleOnProfile,
                item.Membership.Role,
                item.Library.CreatedAt,
                item.Membership.JoinedAt))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        string? nextCursor = hasMore
            ? LibraryCursorCodec.Encode(new LibraryCursor(
                rows[^1].JoinedAt,
                rows[^1].Id))
            : null;
        LibraryListItemResponse[] items =
        [
            .. rows.Select(row => new LibraryListItemResponse(
                row.Id,
                row.Name,
                row.Description,
                row.IsVisibleOnProfile,
                row.Role.ToString(),
                row.CreatedAt,
                row.JoinedAt)),
        ];
        return new LibraryListResponse(items, nextCursor);
    }
}

internal sealed record LibraryListProjection(
    Guid Id,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    LibraryRole Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt);
