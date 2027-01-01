using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

public enum OpenReadingStatus
{
    Reading,
    Paused,
    Completed,
    Abandoned,
}

// Writes down what the user read and how they liked it, one book at a time,
// and runs the timer of reading sessions.
internal sealed class ReadingChangeTools(
    AssistantRequest request,
    IAssistantReadings changes,
    IAccountReadingReader readings,
    IAccountBookReader books,
    ChangeAllowance allowance)
{
    [McpServerTool(
        Name = "start_reading",
        Title = "Start reading a book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingChangeData))]
    [RequiresPermission(AccessPermissions.ReadingWrite, AccessPermissions.ReadingRead)]
    [Description("Notes that the user has begun to read a book of theirs. A book has one open reading at a time.")]
    public Task<CallToolResult> StartAsync(
        [Description("bookId from another tool.")]
        Guid bookId,
        [Description("The day the user began (YYYY-MM-DD). Leave it out when they did not say.")]
        DateOnly? startedOn = null,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            bookId,
            book => changes.StartAsync(request.Actor, book, startedOn, cancellationToken),
            "Started.",
            cancellationToken);

    [McpServerTool(
        Name = "add_past_reading",
        Title = "Add a book I read before",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingChangeData))]
    [RequiresPermission(AccessPermissions.ReadingWrite, AccessPermissions.ReadingRead)]
    [Description(
        "Notes that the user finished a book in the past. Give the day, or only the year, or neither when the " +
        "user does not know; never guess a date. For a book that is being read now use change_reading_status.")]
    public Task<CallToolResult> AddPastAsync(
        [Description("bookId from another tool.")]
        Guid bookId,
        [Description("The day it was finished (YYYY-MM-DD).")]
        DateOnly? finishedOn = null,
        [Description("Only the year, when the user does not know the day.")]
        int? finishedYear = null,
        [Description("The day it was begun (YYYY-MM-DD), if the user said so.")]
        DateOnly? startedOn = null,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            bookId,
            book => changes.AddPastAsync(request.Actor, book, startedOn, finishedOn, finishedYear, cancellationToken),
            "Added to the history.",
            cancellationToken);

    [McpServerTool(
        Name = "change_reading_status",
        Title = "Finish, pause or give up a book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingChangeData))]
    [RequiresPermission(AccessPermissions.ReadingWrite, AccessPermissions.ReadingRead)]
    [Description("Finishes, pauses, resumes or gives up the book the user is reading.")]
    public Task<CallToolResult> ChangeStatusAsync(
        [Description("bookId from list_current_reading.")]
        Guid bookId,
        [Description("Completed when it is finished, Abandoned when given up, Paused, or Reading to go on.")]
        OpenReadingStatus status,
        [Description("The day it ended (YYYY-MM-DD), for Completed and Abandoned. Today when left out.")]
        DateOnly? finishedOn = null,
        CancellationToken cancellationToken = default) =>
        finishedOn is not null && status is OpenReadingStatus.Reading or OpenReadingStatus.Paused
            ? Task.FromResult(ToolResults.Error("finishedOn goes with Completed or Abandoned."))
            : ChangeAsync(
                bookId,
                book => changes.ChangeStatusAsync(request.Actor, book, status.ToString(), finishedOn, cancellationToken),
                "Changed.",
                cancellationToken);

    [McpServerTool(
        Name = "record_reading_progress",
        Title = "Note where I am in a book",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingChangeData))]
    [RequiresPermission(AccessPermissions.ReadingWrite, AccessPermissions.ReadingRead)]
    [Description("Notes the page or the percentage the user has reached in the book they are reading.")]
    public Task<CallToolResult> RecordProgressAsync(
        [Description("bookId from list_current_reading.")]
        Guid bookId,
        [Range(1, int.MaxValue)]
        [Description("The page. Leave percent out with it.")]
        int? page = null,
        [Range(0, 100)]
        [Description("The percentage, 0 to 100, for a book without pages.")]
        decimal? percent = null,
        CancellationToken cancellationToken = default) =>
        page is null == percent is null
            ? Task.FromResult(ToolResults.Error("Give either page or percent."))
            : ChangeAsync(
                bookId,
                book => changes.RecordProgressAsync(
                    request.Actor,
                    book,
                    page is null ? "Percent" : "Page",
                    page ?? percent!.Value,
                    cancellationToken),
                "Noted.",
                cancellationToken);

    [McpServerTool(
        Name = "rate_book",
        Title = "Rate a book",
        ReadOnly = false,
        // It replaces an earlier rating; the answer names that one.
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(ReadingChangeData))]
    [RequiresPermission(AccessPermissions.ReadingWrite, AccessPermissions.ReadingRead)]
    [Description(
        "Gives a book the user's own rating, in place of an earlier one. Use only a number the user said; never " +
        "derive one from their words. A rating is taken away in the app.")]
    public Task<CallToolResult> RateAsync(
        [Description("bookId from another tool.")]
        Guid bookId,
        [Range(0.25, 5)]
        [Description("0.25 to 5 stars, in quarters.")]
        decimal stars,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            bookId,
            book => changes.RateAsync(request.Actor, book, stars, cancellationToken),
            "Rated.",
            cancellationToken);

    [McpServerTool(
        Name = "start_reading_session",
        Title = "Start the reading timer",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(SessionChangeData))]
    [RequiresPermission(AccessPermissions.SessionsWrite, AccessPermissions.ReadingRead)]
    [Description("Starts the timer of a reading session, for a book the user is reading or for none. One runs at a time.")]
    public async Task<CallToolResult> StartSessionAsync(
        [Description("bookId from list_current_reading. Leave it out for a session without a book.")]
        Guid? bookId = null,
        CancellationToken cancellationToken = default)
    {
        AssistantBook? book = null;
        if (bookId is Guid id && (book = await FindAsync(id, cancellationToken)) is null)
        {
            return ToolResults.NoSuchBook();
        }
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Timer) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        AssistantSessionAnswer answer = await changes.StartSessionAsync(
            request.Actor,
            book,
            sessionId: null,
            startedAt: null,
            cancellationToken);
        return answer switch
        {
            { Outcome: AssistantReadingOutcome.Done, Session: { } started } =>
                ToolResults.Ok("The timer runs.", ToData(started)),
            { Outcome: AssistantReadingOutcome.AlreadyOpen, Session: { } running } =>
                ToolResults.Ok("A timer runs already. Nothing was started; it is in the data.", ToData(running)),
            _ => Refused(answer.Outcome),
        };
    }

    [McpServerTool(
        Name = "stop_reading_session",
        Title = "Stop the reading timer",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(SessionChangeData))]
    [RequiresPermission(AccessPermissions.SessionsWrite, AccessPermissions.ReadingRead)]
    [Description("Stops the timer that runs and keeps the session. Ask where the user stopped and use record_reading_progress.")]
    public async Task<CallToolResult> StopSessionAsync(CancellationToken cancellationToken = default)
    {
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Timer) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        AssistantSessionAnswer answer = await changes.StopSessionAsync(
            request.Actor,
            sessionId: null,
            endedAt: null,
            cancellationToken);
        return answer switch
        {
            { Outcome: AssistantReadingOutcome.Done, Session: { } stopped } =>
                ToolResults.Ok("Stopped.", ToData(stopped)),
            { Outcome: AssistantReadingOutcome.NotOpen } => ToolResults.Error("No timer runs."),
            _ => Refused(answer.Outcome),
        };
    }

    private async Task<CallToolResult> ChangeAsync(
        Guid bookId,
        Func<AssistantBook, Task<AssistantReadingOutcome>> change,
        string done,
        CancellationToken cancellationToken)
    {
        if (await FindAsync(bookId, cancellationToken) is not { } book)
        {
            return ToolResults.NoSuchBook();
        }
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Readings) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        Guid accountId = request.Actor.AccountId;
        decimal? before = (await readings.ReadBookAsync(accountId, book.CatalogEntryId, cancellationToken)).Stars;
        AssistantReadingOutcome outcome = await change(book);
        if (outcome is not (AssistantReadingOutcome.Done or AssistantReadingOutcome.Unchanged))
        {
            return Refused(outcome);
        }
        AccountBookReadings after = await readings.ReadBookAsync(accountId, book.CatalogEntryId, cancellationToken);
        return ToolResults.Ok(
            outcome == AssistantReadingOutcome.Done ? done : "It already was so. Nothing was changed.",
            new ReadingChangeData(
                outcome == AssistantReadingOutcome.Done,
                after.Readings.Count == 0 ? null : ReadingTools.ToData(after.Readings[0]),
                after.Stars,
                after.Stars == before ? null : before));
    }

    private async Task<AssistantBook?> FindAsync(Guid bookId, CancellationToken cancellationToken) =>
        await books.FindAsync(request.Actor.AccountId, bookId, cancellationToken) is { } copy
            ? new AssistantBook(copy.Id, copy.CatalogEntryId)
            : null;

    private static SessionChangeData ToData(ReadingSessionResponse session) =>
        new(session.ReadingTitle, session.StartedAt, session.EndedAt, session.DurationSeconds);

    private static CallToolResult Refused(AssistantReadingOutcome outcome) => ToolResults.Error(outcome switch
    {
        AssistantReadingOutcome.NotFound => "The user can no longer open this book.",
        AssistantReadingOutcome.AlreadyOpen =>
            "The user is already reading this book. change_reading_status finishes or pauses it.",
        AssistantReadingOutcome.NotOpen =>
            "The user is not reading this book now. start_reading begins a reading, add_past_reading adds an earlier one.",
        AssistantReadingOutcome.Invalid =>
            "A value is not possible: no day may lie in the future or before the start, and stars go in quarters. " +
            "Nothing was changed.",
        _ => "It was changed in this very moment. Look again and ask the user before you repeat it.",
    });
}
