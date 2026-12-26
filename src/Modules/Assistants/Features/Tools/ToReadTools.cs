using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

// The one thing an assistant can change: the user's own list of books to read.
// Each call changes one entry, names the version it saw, and can be undone.
internal sealed class ToReadTools(
    AssistantRequest request,
    IAssistantToReadList list,
    IAccountBookReader books,
    ChangeAllowance allowance)
{
    [McpServerTool(
        Name = "list_books_to_read",
        Title = "My list of books to read",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadListData))]
    [RequiresPermission(AssistantPermissions.ListsRead)]
    [Description(
        "Returns the user's list of books to read, in the order the user chose. An entry is a book from a " +
        "library or one typed by name that the user does not have yet.")]
    public async Task<CallToolResult> ListAsync(
        [Range(0, int.MaxValue)]
        [Description("Entries to pass over: 0 for the start, then nextSkip.")]
        int skip = 0,
        [Range(1, 100)]
        [Description("Entries per page, 1 to 100.")]
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0)
        {
            return ToolResults.Error("skip is 0 or more.");
        }
        if (limit is < 1 or > 100)
        {
            return ToolResults.Error("limit is 1 to 100.");
        }

        AssistantActor actor = request.Actor;
        ToReadListResponse found = await list.ReadAsync(actor.AccountId, cancellationToken);
        ToReadEntryData[] page = [.. found.Items.Skip(skip).Take(limit).Select(ToData)];
        int next = skip + page.Length;
        return ToolResults.Ok(
            page.Length == found.Items.Count
                ? ToolResults.Count(page.Length, "book to read.", "books to read.")
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{page.Length} of {found.Items.Count} books to read."),
            new ToReadListData(
                found.Revision,
                found.Items.Count,
                page,
                next < found.Items.Count ? next : null,
                NotShared()));
    }

    [McpServerTool(
        Name = "add_book_to_read",
        Title = "Add a book to my reading list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadChangeData))]
    [RequiresPermission(AssistantPermissions.ListsWrite)]
    [Description(
        "Adds one book to the end of the user's list of books to read. Use only when the user asked for it. " +
        "Give bookId for a book in the user's library, or title and author for one the user does not have. " +
        "A book that is already on the list is not added again.")]
    public async Task<CallToolResult> AddAsync(
        [Description("bookId from another tool. Leave title and author out with it.")]
        Guid? bookId = null,
        [MaxLength(AssistantToReadLimits.Title)]
        [Description("Title of a book the user does not have.")]
        string? title = null,
        [MaxLength(AssistantToReadLimits.Author)]
        [Description("Its author.")]
        string? author = null,
        [MaxLength(AssistantToReadLimits.Note)]
        [Description("A short note for the user. Needs the permission for notes.")]
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        AssistantActor actor = request.Actor;
        if (note is not null && !actor.Can(AssistantPermissions.NotesRead))
        {
            return NotesRefused();
        }
        if ((bookId is null) == string.IsNullOrWhiteSpace(title) || (bookId is not null && author is not null))
        {
            return ToolResults.Error("Give either bookId, or title and, if known, author.");
        }

        AddToReadEntryRequest book;
        if (bookId is Guid id)
        {
            CopyDetailResponse? copy = await books.FindAsync(actor.AccountId, id, cancellationToken);
            if (copy is null)
            {
                return ToolResults.Error("The user has no book with this bookId.");
            }
            if (FindFault(null, null, note) is { } noteFault)
            {
                return noteFault;
            }
            book = new AddToReadEntryRequest("LibraryCatalogEntry", copy.CatalogEntryId, Note: note);
        }
        else
        {
            if (FindFault(title, author, note) is { } fault)
            {
                return fault;
            }
            book = new AddToReadEntryRequest(Title: title, Author: author, Note: note);
        }

        if (FindRefusal() is { } refusal)
        {
            return refusal;
        }

        AssistantToReadAnswer answer = await list.AddAsync(actor, book, cancellationToken);
        return answer is { Outcome: AssistantToReadOutcome.AlreadyListed, Entry: { } listed }
            ? ToolResults.Ok(
                "This book is already on the list. Nothing was added; the entry is in the data.",
                new ToReadChangeData(false, answer.ListRevision, ToData(listed), null, NotShared()))
            : Changed(answer, "Added to the end of the list.", "This book is already on the list.");
    }

    [McpServerTool(
        Name = "edit_book_to_read",
        Title = "Correct a book on my reading list",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadChangeData))]
    [RequiresPermission(AssistantPermissions.ListsWrite)]
    [Description(
        "Corrects the note of one entry, and its title and author if it was typed by name (typedByName is " +
        "true). Use only when the user asked for it. The result holds the previous values. The title and " +
        "author of a book from a library can be changed only in Legivum itself.")]
    public async Task<CallToolResult> EditAsync(
        [Description("entryId from list_books_to_read.")]
        Guid entryId,
        [Description("revision of the entry as last read.")]
        long revision,
        [MaxLength(AssistantToReadLimits.Title)]
        [Description("New title. Leave out to keep it.")]
        string? title = null,
        [MaxLength(AssistantToReadLimits.Author)]
        [Description("New author. Leave out to keep it; empty text clears it.")]
        string? author = null,
        [MaxLength(AssistantToReadLimits.Note)]
        [Description("New note. Leave out to keep it; empty text clears it. Needs the permission for notes.")]
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        AssistantActor actor = request.Actor;
        if (note is not null && !actor.Can(AssistantPermissions.NotesRead))
        {
            // It would replace words the assistant was not allowed to see.
            return NotesRefused();
        }
        if (title is null && author is null && note is null)
        {
            return ToolResults.Error("Give a new title, author or note.");
        }
        if ((FindFault(title, author, note) ?? FindRefusal()) is { } fault)
        {
            return fault;
        }

        ToReadEntryResponse? before = (await list.ReadAsync(actor.AccountId, cancellationToken))
            .Items.FirstOrDefault(entry => entry.Id == entryId);
        return Changed(
            await list.CorrectAsync(actor, entryId, revision, title, author, note, cancellationToken),
            "Corrected.",
            "The entry already says that. Nothing was changed.",
            before);
    }

    [McpServerTool(
        Name = "move_book_to_read",
        Title = "Move a book on my reading list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadChangeData))]
    [RequiresPermission(AssistantPermissions.ListsWrite)]
    [Description("Moves one entry of the list of books to read. Use only when the user asked for it.")]
    public async Task<CallToolResult> MoveAsync(
        [Description("entryId from list_books_to_read.")]
        Guid entryId,
        [Description("listRevision as last read. It changes with every change of the order.")]
        long listRevision,
        [Description("entryId of the entry to stand right behind. Leave out to put it first.")]
        Guid? afterEntryId = null,
        CancellationToken cancellationToken = default) =>
        FindRefusal() ?? Changed(
            await list.MoveAsync(
                request.Actor,
                entryId,
                new MoveToReadEntryRequest(listRevision, afterEntryId),
                cancellationToken),
            "Moved.",
            "The entry already stands there. Nothing was changed.");

    [McpServerTool(
        Name = "remove_book_to_read",
        Title = "Take a book off my reading list",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadChangeData))]
    [RequiresPermission(AssistantPermissions.ListsWrite)]
    [Description(
        "Takes one entry off the list of books to read. Use only when the user asked for it. The book itself " +
        "stays in the library, and put_back_book_to_read undoes this for 30 days.")]
    public async Task<CallToolResult> RemoveAsync(
        [Description("entryId from list_books_to_read.")]
        Guid entryId,
        [Description("revision of the entry as last read.")]
        long revision,
        CancellationToken cancellationToken = default) =>
        FindRefusal() ?? Changed(
            await list.RemoveAsync(request.Actor, entryId, revision, cancellationToken),
            "Taken off the list. put_back_book_to_read with the same entryId undoes this for 30 days.",
            "The entry was already off the list. Nothing was changed.");

    [McpServerTool(
        Name = "put_back_book_to_read",
        Title = "Put a book back on my reading list",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ToReadChangeData))]
    [RequiresPermission(AssistantPermissions.ListsWrite)]
    [Description("Undoes remove_book_to_read: puts the entry back where it was.")]
    public async Task<CallToolResult> PutBackAsync(
        [Description("entryId of the entry that was taken off.")]
        Guid entryId,
        CancellationToken cancellationToken = default) =>
        FindRefusal() ?? Changed(
            await list.PutBackAsync(request.Actor, entryId, cancellationToken),
            "It is on the list again.",
            "The entry is on the list already. Nothing was changed.");

    private CallToolResult Changed(
        AssistantToReadAnswer answer,
        string summary,
        string unchangedSummary,
        ToReadEntryResponse? before = null) =>
        answer is { Outcome: AssistantToReadOutcome.Done, Entry: { } entry }
            ? ToolResults.Ok(
                answer.Changed ? summary : unchangedSummary,
                new ToReadChangeData(
                    answer.Changed,
                    answer.ListRevision,
                    ToData(entry),
                    before is null || !answer.Changed ? null : ToData(before),
                    NotShared()))
            : ToolResults.Error(Explain(answer.Outcome));

    // One message for each cause, naming the argument to mend.
    private static string Explain(AssistantToReadOutcome outcome) => outcome switch
    {
        AssistantToReadOutcome.NotFound =>
            "The user's list has no such entry.",
        AssistantToReadOutcome.TitleInvalid =>
            $"title needs 1 to {AssistantToReadLimits.Title} characters on one line.",
        AssistantToReadOutcome.AuthorInvalid =>
            $"author can have {AssistantToReadLimits.Author} characters on one line.",
        AssistantToReadOutcome.NoteInvalid =>
            $"note can have {AssistantToReadLimits.Note} characters.",
        AssistantToReadOutcome.NeighbourNotFound =>
            "afterEntryId must be another entry of the list.",
        AssistantToReadOutcome.Outdated =>
            "The list changed since it was read. Nothing was done; call list_books_to_read and try again.",
        AssistantToReadOutcome.AlreadyListed =>
            "Another entry of the list is the same book. Nothing was changed.",
        AssistantToReadOutcome.KnownBook =>
            "This entry is a book from a library. Its title and author can be changed only in Legivum itself; " +
            "its note can be corrected here.",
        AssistantToReadOutcome.ListFull =>
            "The list is full.",
        _ =>
            "The request was not valid.",
    };

    // A value the list would refuse anyway costs nothing of the allowance.
    private CallToolResult? FindFault(string? title, string? author, string? note) =>
        list.FindFault(title, author, note) is { } fault ? ToolResults.Error(Explain(fault)) : null;

    // Counts the change that follows. Called last, right before the list is.
    private CallToolResult? FindRefusal() =>
        allowance.Take(request.Actor.CredentialId) is { } refusal
            ? ToolResults.Error(string.Create(
                CultureInfo.InvariantCulture,
                $"Too many changes: {refusal.Limit} {(refusal.IsDaily ? "a day" : "a minute")} are allowed. " +
                $"Nothing was done. Try again in {refusal.RetryAfterSeconds} seconds."))
            : null;

    private static CallToolResult NotesRefused() =>
        ToolResults.Error("This access does not include the user's notes, so note cannot be used.");

    private ToReadEntryData ToData(ToReadEntryResponse entry) => new(
        entry.Id,
        entry.Title,
        entry.Author,
        entry.Book?.CopyId,
        entry.WorkId is null,
        request.Actor.Can(AssistantPermissions.ReadingRead)
            ? entry.Reading is not null
            : null,
        request.Actor.Can(AssistantPermissions.NotesRead) ? ToolResults.Bounded(entry.Note) : null,
        entry.AddedAt,
        entry.Revision);

    private string[] NotShared() =>
    [
        .. request.Actor.Can(AssistantPermissions.ReadingRead) ? Array.Empty<string>() : ["readingNow"],
        .. request.Actor.Can(AssistantPermissions.NotesRead) ? Array.Empty<string>() : ["note"],
    ];
}
