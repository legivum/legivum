using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

// Changes one book of a library. Its members see that, so the answers say what
// was there before.
internal sealed class BookChangeTools(
    AssistantRequest request,
    IAssistantBookEditor editor,
    ChangeAllowance allowance)
{
    [McpServerTool(
        Name = "edit_book",
        Title = "Correct the details of a book",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(BookChangeData))]
    [RequiresPermission(AccessPermissions.BooksWrite, AccessPermissions.BooksRead)]
    [Description(
        "Corrects publication details of one book. Everyone in the library sees the change. What is left out " +
        "stays. Use what the user or the book itself says; if you know a detail only from memory, say so and ask " +
        "first. The answer holds the values before.")]
    public Task<CallToolResult> EditAsync(
        [Description("bookId from search_books.")]
        Guid bookId,
        [MaxLength(500)]
        string? title = null,
        [MaxLength(500)]
        string? subtitle = null,
        [MaxLength(500)]
        [Description("The title in the language it was written in.")]
        string? originalTitle = null,
        [MaxLength(50)]
        [Description("All authors, in order.")]
        IReadOnlyList<string>? authors = null,
        [MaxLength(50)]
        [Description("All translators, in order.")]
        IReadOnlyList<string>? translators = null,
        [MaxLength(300)]
        string? publisher = null,
        int? publicationYear = null,
        int? pageCount = null,
        [MaxLength(32)]
        string? isbn = null,
        [MaxLength(35)]
        [Description("Language of this edition as a code, such as tr or en.")]
        string? language = null,
        [MaxLength(300)]
        [Description("The publisher's series.")]
        string? seriesTitle = null,
        [MaxLength(40)]
        [Description("The number in the series as printed.")]
        string? seriesNumber = null,
        [Description("Details to make empty.")]
        IReadOnlyList<BookDetail>? clear = null,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            bookId,
            () => editor.CorrectAsync(
                request.Actor,
                bookId,
                new BookCorrection(
                    title,
                    subtitle,
                    originalTitle,
                    authors,
                    translators,
                    publisher,
                    publicationYear,
                    pageCount,
                    isbn,
                    language,
                    seriesTitle,
                    seriesNumber,
                    clear),
                cancellationToken),
            "Corrected.");

    [McpServerTool(
        Name = "move_book",
        Title = "Say where a book stands",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(BookChangeData))]
    [RequiresPermission(
        AccessPermissions.LocationsWrite,
        AccessPermissions.LocationsRead,
        AccessPermissions.BooksRead)]
    [Description("Notes the place where a copy stands. It makes no new places; those are made in the app.")]
    public Task<CallToolResult> MoveAsync(
        [Description("bookId from search_books.")]
        Guid bookId,
        [Description("placeId from get_library_overview, of the same library. Null when it has no place.")]
        Guid? placeId,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(bookId, () => editor.MoveAsync(request.Actor, bookId, placeId, cancellationToken), "Noted.");

    [McpServerTool(
        Name = "archive_book",
        Title = "Archive a book or bring it back",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(BookChangeData))]
    [RequiresPermission(AccessPermissions.BooksWrite, AccessPermissions.BooksRead)]
    [Description(
        "Puts a copy the user no longer has into the archive, or brings it back. Nothing is deleted: its readings " +
        "and notes stay.")]
    public Task<CallToolResult> ArchiveAsync(
        [Description("bookId from search_books.")]
        Guid bookId,
        [Description("True to archive, false to bring it back.")]
        bool archived,
        CancellationToken cancellationToken = default) =>
        ChangeAsync(
            bookId,
            () => editor.SetArchivedAsync(request.Actor, bookId, archived, cancellationToken),
            archived ? "Archived." : "Brought back.");

    private async Task<CallToolResult> ChangeAsync(
        Guid bookId,
        Func<Task<AssistantBookAnswer>> change,
        string done)
    {
        if (allowance.Take(request.Actor.CredentialId, ChangeKind.Books) is { } refusal)
        {
            return ToolResults.Refused(refusal);
        }
        AssistantBookAnswer answer = await change();
        return answer is { Before: { } before, After: { } after }
            ? ToolResults.Ok(
                answer.Outcome == AssistantBookOutcome.Done ? done : "It already was so. Nothing was changed.",
                new BookChangeData(answer.Outcome == AssistantBookOutcome.Done, bookId, Compare(before, after)))
            : ToolResults.Error(answer.Outcome switch
            {
                AssistantBookOutcome.NotFound => "The user has no book with this bookId that can be edited.",
                AssistantBookOutcome.Forbidden =>
                    "The user may look at this library but not edit its books. Nothing was changed.",
                AssistantBookOutcome.PlaceNotFound => "This library has no place with this placeId.",
                AssistantBookOutcome.Archived => "The copy is in the archive. archive_book brings it back first.",
                AssistantBookOutcome.Invalid =>
                    "A value is not possible, such as an ISBN with a wrong digit. Nothing was changed.",
                _ => "The book was changed in this very moment. Look again and ask the user before you repeat it.",
            });
    }

    private ChangedDetailData[] Compare(CopyDetailResponse before, CopyDetailResponse after)
    {
        bool seesPlaces = request.Actor.Can(AccessPermissions.LocationsRead);
        return
        [
            .. Describe(before).Zip(Describe(after))
                .Where(pair => pair.First.Value != pair.Second.Value)
                .Select(pair => new ChangedDetailData(pair.First.Name, pair.First.Value, pair.Second.Value)),
        ];

        IEnumerable<(string Name, string? Value)> Describe(CopyDetailResponse copy) =>
        [
            ("title", copy.Edition?.Title),
            ("subtitle", copy.Edition?.Subtitle),
            ("originalTitle", copy.Edition?.OriginalTitle),
            ("authors", string.Join("; ", copy.Edition?.Authors ?? [])),
            ("translators", string.Join("; ", copy.Edition?.Translators ?? [])),
            ("publisher", copy.Edition?.Publisher),
            ("publicationYear", Number(copy.Edition?.PublicationYear)),
            ("pageCount", Number(copy.Edition?.PageCount)),
            ("isbn", copy.Edition?.Isbn),
            ("language", copy.Edition?.EditionLanguage),
            ("seriesTitle", copy.Edition?.SeriesTitle),
            ("seriesNumber", copy.Edition?.SeriesNumber),
            ("archived", copy.State == "Active" ? "no" : "yes"),
            ("place", seesPlaces ? copy.Location?.Name : null),
        ];
    }

    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);
}
