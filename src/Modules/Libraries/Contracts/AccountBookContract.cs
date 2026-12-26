namespace Legivum.Modules.Libraries.Contracts;

// Reads one account's books for another module, by the same rules and queries
// as the HTTP API: only active memberships count, checked in the query itself.
public sealed record AccountBookQuery(
    string? Query = null,
    Guid? LibraryId = null,
    string? ReadingStatus = null,
    string? Sort = null,
    int? Limit = null,
    string? Cursor = null);

public interface IAccountBookReader
{
    // Null when a filter, the limit or the cursor is not valid.
    Task<BookSearchResponse?> SearchAsync(
        Guid accountId,
        AccountBookQuery query,
        CancellationToken cancellationToken);

    // Null when the copy does not exist or the account may not see it.
    Task<CopyDetailResponse?> FindAsync(
        Guid accountId,
        Guid copyId,
        CancellationToken cancellationToken);

    // The same answer for a library that does not exist and one the account is
    // no member of.
    Task<bool> HasLibraryAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken);

    Task<LibraryListResponse> ListLibrariesAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}
