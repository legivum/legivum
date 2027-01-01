using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

// The user's own words about their reading, and their goal for the year.
internal sealed class NoteTools(
    AssistantRequest request,
    IAssistantReadings changes,
    IAssistantGoal goal,
    IAccountBookReader books,
    ChangeAllowance allowance)
{
    [McpServerTool(
        Name = "add_reading_note",
        Title = "Keep a quote or a thought",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(NoteChangeData))]
    [RequiresPermission(AccessPermissions.ReadingNotesWrite, AccessPermissions.ReadingNotesRead)]
    [Description(
        "Keeps a quote from a book, a thought of the user about it, or both. Write the user's words as they said " +
        "them; do not add your own or a quote you remember.")]
    public async Task<CallToolResult> AddAsync(
        [Description("bookId from another tool.")]
        Guid bookId,
        [MaxLength(5_000)]
        [Description("Words copied from the book.")]
        string? quote = null,
        [MaxLength(10_000)]
        [Description("What the user thinks about it.")]
        string? text = null,
        [Range(1, 100_000)]
        [Description("The page it is on.")]
        int? page = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(quote) && string.IsNullOrWhiteSpace(text))
        {
            return ToolResults.Error("Give a quote, a text or both.");
        }
        if (await books.FindAsync(request.Actor.AccountId, bookId, cancellationToken) is not { } copy)
        {
            return ToolResults.NoSuchBook();
        }
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Notes) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        return Answer(
            await changes.AddNoteAsync(
                request.Actor, new AssistantBook(copy.Id, copy.CatalogEntryId), quote, text, page, cancellationToken),
            "Kept.");
    }

    [McpServerTool(
        Name = "change_reading_note",
        Title = "Change a note of mine",
        ReadOnly = false,
        // It replaces words; the answer holds the earlier ones.
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(NoteChangeData))]
    [RequiresPermission(AccessPermissions.ReadingNotesWrite, AccessPermissions.ReadingNotesRead)]
    [Description(
        "Changes a quote or a thought the user kept. What is left out stays; empty text clears it. The answer " +
        "holds the words before, so that you can give them back. A note is deleted in the app.")]
    public async Task<CallToolResult> ChangeAsync(
        [Description("noteId from list_reading_notes.")]
        Guid noteId,
        [MaxLength(5_000)]
        [Description("The words of the book as they should be.")]
        string? quote = null,
        [MaxLength(10_000)]
        [Description("The user's words as they should be. Long ones are cut short in list_reading_notes: then ask the user for all of it.")]
        string? text = null,
        [Range(0, 100_000)]
        [Description("The page; 0 takes it away.")]
        int? page = null,
        CancellationToken cancellationToken = default)
    {
        if (quote is null && text is null && page is null)
        {
            return ToolResults.Error("Give what should change.");
        }
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Notes) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        return Answer(
            await changes.ChangeNoteAsync(request.Actor, noteId, quote, text, page, cancellationToken),
            "Changed.");
    }

    [McpServerTool(
        Name = "set_reading_goal",
        Title = "Set my reading goal",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(GoalChangeData))]
    [RequiresPermission(AccessPermissions.GoalsWrite, AccessPermissions.GoalsRead)]
    [Description("Sets how many books the user wants to finish in a year, in place of an earlier goal.")]
    public async Task<CallToolResult> SetGoalAsync(
        [Range(1, 10_000)]
        [Description("The number of books.")]
        int targetBooks,
        [Description("The year, such as 2027. This year when left out.")]
        int? year = null,
        CancellationToken cancellationToken = default)
    {
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Goal) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        AssistantGoalAnswer answer = await goal.SetAsync(request.Actor, year, targetBooks, cancellationToken);
        return answer.Goal is { } now
            ? ToolResults.Ok(
                answer.Outcome == AssistantGoalOutcome.Done ? "The goal is set." : "This already is the goal.",
                new GoalChangeData(
                    answer.Outcome == AssistantGoalOutcome.Done,
                    now.Year,
                    now.TargetBooks,
                    answer.PreviousTarget,
                    now.FinishedBooks))
            : ToolResults.Error(answer.Outcome switch
            {
                AssistantGoalOutcome.YearInvalid => "year is out of range.",
                AssistantGoalOutcome.TargetInvalid => "targetBooks is out of range.",
                _ => "The goal was changed in this very moment. Look again and ask the user before you repeat it.",
            });
    }

    private static CallToolResult Answer(AssistantNoteAnswer answer, string done) => answer.Note is { } note
        ? ToolResults.Ok(
            answer.Outcome == AssistantReadingOutcome.Done ? done : "It already was so. Nothing was changed.",
            new NoteChangeData(
                answer.Outcome == AssistantReadingOutcome.Done,
                ToData(note),
                answer.Previous is { } before ? ToData(before) : null))
        : ToolResults.Error(answer.Outcome switch
        {
            AssistantReadingOutcome.NotFound => "The user has no such note or can no longer open the book.",
            AssistantReadingOutcome.LimitReached => "This book has as many notes as it can have.",
            AssistantReadingOutcome.Invalid =>
                "The note is empty, too long, or its page is not possible. Nothing was changed.",
            _ => "The note was changed in this very moment. Look again and ask the user before you repeat it.",
        });

    private static NoteWordsData ToData(ReadingNoteResponse note) => new(note.Id, note.Quote, note.Text, note.Page);
}
