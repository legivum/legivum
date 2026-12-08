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
        IQueryable<MembershipLibrary> query = Memberships(accountId);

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
            .Select(Project())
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
        LibraryListItemResponse[] items = [.. rows.Select(ToResponse)];
        return new LibraryListResponse(items, nextCursor);
    }

    // One library, only for a member; anyone else cannot tell it exists.
    internal async Task<LibraryListItemResponse?> GetAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryListProjection? row = await Memberships(accountId)
            .Where(item => item.Library.Id == libraryId)
            .Select(Project())
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : ToResponse(row);
    }

    private IQueryable<MembershipLibrary> Memberships(Guid accountId) =>
        database
            .Set<LibraryMembership>()
            .AsNoTracking()
            .Join(
                database.Set<Library>().AsNoTracking(),
                membership => membership.LibraryId,
                library => library.Id,
                (membership, library) => new MembershipLibrary
                {
                    Membership = membership,
                    Library = library,
                })
            .Where(item => item.Membership.AccountId == accountId);

    private System.Linq.Expressions.Expression<Func<MembershipLibrary, LibraryListProjection>> Project() =>
        item => new LibraryListProjection(
            item.Library.Id,
            item.Library.Name,
            item.Library.Description,
            item.Library.IsVisibleOnProfile,
            item.Membership.Role,
            item.Library.CreatedAt,
            item.Membership.JoinedAt,
            database.Set<Copy>().Count(copy =>
                copy.LibraryId == item.Library.Id &&
                copy.State == CopyState.Active));

    private static LibraryListItemResponse ToResponse(LibraryListProjection row) =>
        new(
            row.Id,
            row.Name,
            row.Description,
            row.IsVisibleOnProfile,
            row.Role.ToString(),
            row.CreatedAt,
            row.JoinedAt,
            row.ActiveBookCount);
}

// A member-initialised shape (not a positional record) so EF Core can keep
// translating member access after the join.
internal sealed class MembershipLibrary
{
    internal required LibraryMembership Membership { get; init; }
    internal required Library Library { get; init; }
}

internal sealed record LibraryListProjection(
    Guid Id,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    LibraryRole Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt,
    int ActiveBookCount);
