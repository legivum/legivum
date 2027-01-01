using Legivum.BuildingBlocks.Persistence;

namespace Legivum.Modules.Intake.Contracts;

// What the copying of a phone made in one library, each record with the revision
// the copying left it at. The server removes nothing that is not named or stands
// at another revision.
public sealed record CopiedLibraryRecords(
    IReadOnlyList<CopiedBookRecords> Books,
    IReadOnlyList<Guid>? LocationIds = null);

public sealed record CopiedBookRecords(
    Guid CopyId,
    long CopyRevision,
    // Of the title, the authors and the other details.
    long DetailsRevision,
    // 0 when the copying sent neither a photo nor a design.
    long CoverRevision = 0,
    long? RatingRevision = null,
    RecordRevision? ToReadEntry = null,
    IReadOnlyList<RecordRevision>? Attempts = null,
    IReadOnlyList<RecordRevision>? Sessions = null,
    IReadOnlyList<RecordRevision>? Notes = null);

public sealed record TakeBackLibraryRequest(
    CopiedLibraryRecords Copied,
    string ConfirmationToken);

public sealed record LibraryTakeBackResponse(
    LibraryTakeBackCountResponse Removes,
    // Whether the library goes as well.
    bool RemovesLibrary,
    // Why it stays: Books, Places, Categories, Members or Invitations.
    string? LibraryStaysBecause,
    // Books that are new or were changed or used since. Each stays with
    // everything that belongs to it.
    int KeptCount,
    // The first hundred of them.
    IReadOnlyList<KeptCopiedBookResponse> Kept);

public sealed record LibraryTakeBackCountResponse(
    int Books,
    int Photos,
    int Readings,
    int Sessions,
    int Ratings,
    int Notes,
    int ToRead,
    int Places);

public sealed record KeptCopiedBookResponse(
    string Title,
    // New, Details, Copy, Cover, Categories, Reading, ToRead, or InUse when
    // something outside the account or the library refers to it.
    string Reason);

public sealed record LibraryTakeBackPreviewResponse(
    LibraryTakeBackResponse Outcome,
    // Stands for exactly what would be removed.
    string ConfirmationToken);
