namespace Legivum.Modules.IdentityAccess.Contracts;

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

public enum AssistantCategoryChange
{
    PlanCarriedOut,
    PlanUndone,
}

// What an assistant changed of the account's readings, notes, goal and books.
public enum AssistantDataChange
{
    ReadingStarted,
    PastReadingAdded,
    ReadingStatusChanged,
    ProgressRecorded,
    BookRated,
    SessionStarted,
    SessionStopped,
    SessionRecorded,
    NoteAdded,
    NoteChanged,
    GoalSet,
    BookCorrected,
    CopyMoved,
    CopyArchived,
    CopyRestored,
}

public interface IAssistantAuditRecorder
{
    // Adds the entry to the caller's unit of work, so it is stored together
    // with the change or not at all. It names the credential, never a book.
    void RecordReadingListChange(AssistantActor actor, AssistantListChange change);

    // The same for a plan that gave or took categories.
    void RecordCategoryChange(AssistantActor actor, AssistantCategoryChange change);

    void RecordDataChange(AssistantActor actor, AssistantDataChange change);
}

public static class AssistantEndpoint
{
    // The path for assistants. It accepts their credentials and nothing else. On
    // the ordinary API an access key works where AccessKeyOpening says so.
    public const string Path = "/mcp";
}
