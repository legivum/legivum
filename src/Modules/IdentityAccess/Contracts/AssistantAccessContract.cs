namespace Legivum.Modules.IdentityAccess.Contracts;

// What an assistant may be allowed to do. The names are a versioned public
// contract: a stored name is never given a wider meaning later, and a new
// ability gets a new name that has to be granted separately.
public static class AssistantPermissions
{
    public const string BooksRead = "books:read";
    public const string ReadingRead = "reading:read";

    // Sensitive reads. Neither is implied by another permission.
    public const string LocationsRead = "locations:read";
    public const string NotesRead = "notes:read";

    // The account's list of books to read, and nothing beside it.
    public const string ListsRead = "lists:read";
    public const string ListsWrite = "lists:write";

    public static IReadOnlyList<string> All { get; } =
        [BooksRead, ReadingRead, ListsRead, LocationsRead, NotesRead, ListsWrite];

    // Accepts known names only, and puts them in catalogue order.
    public static bool TryNormalize(
        IReadOnlyCollection<string>? requested,
        out IReadOnlyList<string> permissions)
    {
        permissions = [];
        if (requested is null ||
            requested.Count is 0 ||
            requested.Count > All.Count ||
            requested.Any(name => !All.Contains(name, StringComparer.Ordinal)))
        {
            return false;
        }

        permissions = [.. All.Where(name => requested.Contains(name, StringComparer.Ordinal))];
        // A note or a place is always part of something else, so a sensitive
        // permission alone would open nothing; and a list that may be changed
        // has to be seen.
        return (permissions.Contains(BooksRead) ||
                permissions.Contains(ReadingRead) ||
                permissions.Contains(ListsRead)) &&
            (!permissions.Contains(ListsWrite) || permissions.Contains(ListsRead));
    }
}

public enum AssistantCredentialKind
{
    AccessKey,
    Connection,
}

// The verified caller behind one assistant request. It never carries a role:
// what the account may see is decided by the same queries as for the account
// itself, at the time of the call.
public sealed record AssistantActor(
    Guid AccountId,
    AssistantCredentialKind CredentialKind,
    Guid CredentialId,
    IReadOnlyList<string> Permissions)
{
    public bool Can(string permission) =>
        Permissions.Contains(permission, StringComparer.Ordinal);
}

public interface IAssistantAuthenticator
{
    // Where an assistant without a credential learns how to sign in; null when
    // this instance cannot offer that.
    string? ResourceMetadataAddress { get; }

    // Tells whether this server issued the credential at some time. Null for
    // anything else, and an invented one never causes a read. The name identifies it
    // for limits only: it may have ended since, so it never grants access.
    Task<string?> RecognizeAsync(
        string credential,
        CancellationToken cancellationToken);

    // Null for every credential that does not work now: malformed, unknown,
    // expired, revoked, or owned by an account that is no longer active.
    Task<AssistantActor?> AuthenticateAsync(
        string credential,
        CancellationToken cancellationToken);
}

public enum AssistantListChange
{
    Added,
    Corrected,
    Moved,
    Removed,
    PutBack,
}

public interface IAssistantAuditRecorder
{
    // Adds the entry to the caller's unit of work, so it is stored together
    // with the change or not at all. It names the credential, never a book.
    void RecordReadingListChange(AssistantActor actor, AssistantListChange change);
}

public static class AssistantEndpoint
{
    // The one path that accepts assistant credentials. The ordinary API never
    // does, and this path accepts nothing else.
    public const string Path = "/mcp";
}
