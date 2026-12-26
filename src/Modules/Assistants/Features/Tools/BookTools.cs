using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Legivum.Modules.Assistants.Features.Tools;

internal sealed class BookTools(
    AssistantRequest request,
    IAccountBookReader books,
    IAccountReadingReader readings)
{
    [McpServerTool(
        Name = "search_books",
        Title = "Search my books",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(BookSearchData))]
    [RequiresPermission(AssistantPermissions.BooksRead)]
    [Description(
        "Finds books the user owns, by title, author, translator or ISBN. Leave the query out to " +
        "list all books. Filter by readingStatus to find, for example, books the user owns but " +
        "has not started. Returns one page; follow nextCursor for more. Only the first page has totalCount.")]
    public async Task<CallToolResult> SearchAsync(
        [MaxLength(100)]
        [Description("Words of a title, author or translator, at least two letters, or an ISBN.")]
        string? query = null,
        [Description("Only books in this reading state.")]
        BookReadingStatus? readingStatus = null,
        [Description("Only books of this library; IDs come from get_library_overview.")]
        Guid? libraryId = null,
        [Description("Newest first (default) or by title.")]
        BookOrder order = BookOrder.Newest,
        [Range(1, 50)]
        [Description("Books per page, 1 to 50.")]
        int limit = 20,
        [Description("nextCursor of the previous page, with the same other arguments.")]
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        AssistantActor actor = request.Actor;
        bool mayReadReadings = actor.Can(AssistantPermissions.ReadingRead);
        bool mayReadLocations = actor.Can(AssistantPermissions.LocationsRead);
        if (readingStatus is not null && !mayReadReadings)
        {
            // Filtering would tell what the missing permission hides.
            return ToolResults.Error("This access does not include the user's reading, so readingStatus cannot be used.");
        }

        if (libraryId is Guid library &&
            !await books.HasLibraryAsync(actor.AccountId, library, cancellationToken))
        {
            return ToolResults.Error("The user has no library with this libraryId.");
        }
        if (limit is < 1 or > 50)
        {
            return ToolResults.Error("limit is 1 to 50.");
        }

        BookSearchResponse? found = await books.SearchAsync(
            actor.AccountId,
            new AccountBookQuery(
                query,
                libraryId,
                readingStatus?.ToString(),
                order.ToString(),
                limit,
                cursor),
            cancellationToken);
        if (found is null)
        {
            return ToolResults.Error(
                cursor is null || !IsSearchable(query)
                    ? "query needs 2 to 100 characters on one line."
                    : "cursor is not valid. It works only with the arguments it came from.");
        }

        IReadOnlyDictionary<Guid, decimal>? stars = mayReadReadings
            ? await readings.ReadStarsAsync(
                actor.AccountId,
                [.. found.Items.Select(book => book.WorkId)],
                cancellationToken)
            : null;
        var data = new BookSearchData(
            [.. found.Items.Select(book => new BookData(
                book.CopyId,
                book.Title,
                book.Subtitle,
                book.Authors,
                book.Translators,
                book.Isbn,
                book.Format,
                book.LibraryId,
                book.LibraryName,
                mayReadReadings ? book.ReadingStatus ?? nameof(BookReadingStatus.NotStarted) : null,
                mayReadReadings ? book.HasCompleted : null,
                stars is not null && stars.TryGetValue(book.WorkId, out decimal rated) ? rated : null,
                mayReadLocations ? book.LocationName : null,
                book.CreatedAt))],
            found.TotalCount,
            found.NextCursor,
            NotShared(
                (mayReadReadings, ["readingStatus", "hasBeenRead", "stars"]),
                (mayReadLocations, ["location"])));
        return ToolResults.Ok(
            (found.TotalCount is int total && total != data.Books.Count
                ? string.Create(CultureInfo.InvariantCulture, $"{data.Books.Count} of {total} matching books.")
                : ToolResults.Count(data.Books.Count, "matching book.", "matching books.")) +
                (data.NextCursor is null ? string.Empty : " More are available."),
            data);
    }

    [McpServerTool(
        Name = "get_book",
        Title = "Look at one book",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(BookDetailData))]
    [RequiresPermission(AssistantPermissions.BooksRead)]
    [Description(
        "Returns one book of the user with its publication details and, where allowed, the user's " +
        "readings of it, its place in the house and the user's notes.")]
    public async Task<CallToolResult> GetAsync(
        [Description("bookId from another tool.")]
        Guid bookId,
        CancellationToken cancellationToken = default)
    {
        AssistantActor actor = request.Actor;
        bool mayReadReadings = actor.Can(AssistantPermissions.ReadingRead);
        bool mayReadLocations = actor.Can(AssistantPermissions.LocationsRead);
        bool mayReadNotes = actor.Can(AssistantPermissions.NotesRead);
        CopyDetailResponse? copy = await books.FindAsync(actor.AccountId, bookId, cancellationToken);
        if (copy is null)
        {
            // The same answer whether it never existed or belongs to others.
            return ToolResults.Error("The user has no book with this bookId.");
        }

        AccountBookReadings? history = mayReadReadings
            ? await readings.ReadBookAsync(actor.AccountId, copy.CatalogEntryId, cancellationToken)
            : null;
        return ToolResults.Ok(
            "One book.",
            new BookDetailData(
                copy.Id,
                copy.Title,
                copy.Subtitle,
                copy.Edition?.OriginalTitle,
                copy.Authors,
                copy.Translators,
                copy.Edition?.Publisher,
                copy.Edition?.PublicationYear,
                copy.Edition?.EditionLanguage,
                copy.Edition?.PageCount,
                copy.Edition?.DurationSeconds,
                copy.Isbn,
                copy.Format,
                copy.LibraryId,
                copy.State != "Active",
                copy.CreatedAt,
                mayReadLocations ? copy.Location?.Name : null,
                mayReadNotes ? ToolResults.Bounded(copy.Note) : null,
                history?.Stars,
                history is null ? null : [.. history.Readings.Select(ReadingTools.ToData)],
                history is null
                    ? null
                    : [.. history.Sessions.Select(session => new ReadingSessionData(
                        session.StartedAt,
                        session.DurationSeconds,
                        mayReadNotes ? ToolResults.Bounded(session.Note) : null))],
                NotShared(
                    (mayReadReadings, ["stars", "readings", "recentSessions"]),
                    (mayReadLocations, ["location"]),
                    (mayReadNotes, mayReadReadings ? ["note", "recentSessions.note"] : ["note"]))));
    }

    [McpServerTool(
        Name = "get_library_overview",
        Title = "Overview of my library",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(LibraryOverviewData))]
    [RequiresPermission(AssistantPermissions.BooksRead)]
    [Description(
        "Returns the user's libraries with their number of books and, where allowed, how many books " +
        "are unread, being read and finished. A good first call.")]
    public async Task<CallToolResult> OverviewAsync(CancellationToken cancellationToken = default)
    {
        AssistantActor actor = request.Actor;
        bool mayReadReadings = actor.Can(AssistantPermissions.ReadingRead);
        LibraryListResponse libraries = await books.ListLibrariesAsync(actor.AccountId, cancellationToken);
        ReadingCountsData? counts = null;
        if (mayReadReadings)
        {
            AccountReadingSummary summary = await readings.SummarizeAsync(actor.AccountId, cancellationToken);
            BookSearchResponse? unread = await books.SearchAsync(
                actor.AccountId,
                new AccountBookQuery(ReadingStatus: nameof(BookReadingStatus.NotStarted), Limit: 1),
                cancellationToken);
            counts = new ReadingCountsData(
                unread?.TotalCount ?? 0,
                summary.Reading,
                summary.Paused,
                summary.Completed,
                summary.Abandoned);
        }

        var data = new LibraryOverviewData(
            [.. libraries.Items.Select(library => new LibraryData(
                library.Id,
                library.Name,
                library.ActiveBookCount ?? 0))],
            libraries.Items.Sum(library => library.ActiveBookCount ?? 0),
            counts,
            NotShared((mayReadReadings, ["reading"])));
        return ToolResults.Ok(
            $"{ToolResults.Count(data.BookCount, "book", "books")} in " +
                $"{ToolResults.Count(data.Libraries.Count, "library", "libraries")}.",
            data);
    }

    // Tells a wrong query from a wrong cursor; the search itself decides.
    private static bool IsSearchable(string? query) =>
        query?.Trim() is not { Length: > 0 } words ||
        (words.EnumerateRunes().Count() is >= 2 and <= 100 && words.IndexOfAny(['\r', '\n', '\0']) < 0);

    private static string[] NotShared(params (bool Allowed, string[] Fields)[] groups) =>
        [.. groups.Where(group => !group.Allowed).SelectMany(group => group.Fields)];
}
