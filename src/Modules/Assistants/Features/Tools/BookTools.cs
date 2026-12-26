using System.ComponentModel;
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
        "has not started. Returns one page; follow nextCursor for more.")]
    public async Task<CallToolResult> SearchAsync(
        [Description("At least two letters of a title, author or translator, or an ISBN.")]
        string? query = null,
        [Description("Only books in this reading state.")]
        BookReadingStatus? readingStatus = null,
        [Description("Only books of this library; IDs come from get_library_overview.")]
        Guid? libraryId = null,
        [Description("Newest first (default) or by title.")]
        BookOrder order = BookOrder.Newest,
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
                "The search was not valid. A query needs 2 to 100 characters, limit is 1 to 50, and a " +
                "cursor works only with the arguments it came from.");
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
        string total = found.TotalCount is int count
            ? string.Create(CultureInfo.InvariantCulture, $" of {count}")
            : string.Empty;
        return ToolResults.Ok(
            string.Create(CultureInfo.InvariantCulture, $"{data.Books.Count}{total} matching books.") +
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
            string.Create(
                CultureInfo.InvariantCulture,
                $"{data.BookCount} books in {data.Libraries.Count} libraries."),
            data);
    }

    private static string[] NotShared(params (bool Allowed, string[] Fields)[] groups) =>
        [.. groups.Where(group => !group.Allowed).SelectMany(group => group.Fields)];
}
