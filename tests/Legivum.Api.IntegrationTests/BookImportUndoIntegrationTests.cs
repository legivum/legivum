using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class BookImportUndoIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private HttpClient client = null!;
    private Person owner = null!;
    private Person editor = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Undo_RemovesExactlyWhatTheImportAdded()
    {
        using HttpClient created = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        client = created;
        owner = await CompleteSetupAsync();
        editor = await CreateEditorAsync();

        await EverythingIsAsItWasBeforeAsync();
        await WhatWasTouchedStaysWholeAsync();
        await EntriesOfOneBookStayTogetherAsync();
        await WhatTheReaderTookAwayKeepsNothingAsync();
        await CategoriesThatWereArrangedStayAsync();
        await AChangeAfterThePreviewStopsEverythingAsync();
        await AChangeInThatVeryMomentStopsEverythingAsync();
        await TwoRequestsAtOnceUndoItOnceAsync();
        await OnlyWhoImportedMayUndoAsync();
    }

    private async Task EverythingIsAsItWasBeforeAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Home");
        // Here before: one book with a reading, one on the list to read, and a
        // category that the import uses as well.
        JsonElement read = await AddBookAsync(libraryId, "Solaris", "Stanisław Lem", "9780156027601");
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = Entry(read),
            status = "Completed",
            finishedYear = 2019,
        });
        JsonElement listed = await AddBookAsync(libraryId, "The Left Hand of Darkness", "Ursula K. Le Guin", "9780441478125");
        await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries",
            new { targetKind = "LibraryCatalogEntry", targetId = Entry(listed) });
        await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries", new { title = "Typed by hand" });
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, Entry(read)) + "/categories", new { names = Names("Sci-Fi") });
        string[] before = await SnapshotAsync();

        object[] rows =
        [
            Row("1", "Kürk Mantolu Madonna", "Sabahattin Ali", isbn: "9789753638029", status: "Finished",
                finishedOn: "2024-05-17", stars: 5, notes: ["Çok sevdim.", "Ödünç"], categories: ["Roman", "Sci-Fi"]),
            Row("2", "Dune", "Frank Herbert", place: "Archive", status: "Finished", categories: ["Sci-Fi"]),
            Row("3", "Tutunamayanlar", "Oğuz Atay", status: "Reading", categories: ["Roman"]),
            Row("4", "Middlemarch", "George Eliot", status: "ToRead"),
            // Here before, and the import completes them.
            Row("5", "Solaris", "Stanisław Lem", isbn: "9780156027601", status: "Finished", stars: 4, notes: ["Okyanus"]),
            Row("6", "The Left Hand of Darkness", "Ursula K. Le Guin", isbn: "9780441478125", status: "Finished"),
            Row("7", "İnce Memed 4", "Yaşar Kemal", place: "None", status: "ToRead"),
            Row("8", "Yaban", "Yakup Kadri Karaosmanoğlu", place: "None", status: "ToRead"),
        ];
        var importId = Guid.NewGuid();
        // In two parts, as a client sends a long list, and one part twice.
        await ImportAsync(libraryId, importId, rows[..5]);
        await ImportAsync(libraryId, importId, rows[5..]);
        await ImportAsync(libraryId, importId, rows[5..], isRepeated: true);
        Assert.Equal(["Typed by hand", "Middlemarch", "İnce Memed 4", "Yaban"], await ListedAsync());

        JsonElement import = Assert.Single((await ImportsAsync(libraryId)).EnumerateArray());
        Assert.Equal(importId, Id(import));
        Assert.Equal(8, import.GetProperty("bookCount").GetInt32());
        Assert.Equal("goodreads", import.GetProperty("source").GetString());
        string[] imported = await SnapshotAsync();
        JsonElement preview = await PreviewAsync(libraryId, importId);
        // Looking changes nothing.
        Assert.Equal(imported, await SnapshotAsync());
        Assert.Equal(0, preview.GetProperty("keptCount").GetInt32());
        Assert.Equal(
            "books 4, readings 4, ratings 2, notes 3, toRead 3, categories 1, returnsToList 1",
            Counts(preview));

        JsonElement undone = await UndoAsync(libraryId, importId, preview);
        Assert.Equal(0, undone.GetProperty("keptCount").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, undone.GetProperty("undoneAt").ValueKind);
        // Row by row in every table: what was here is as it was, the rest is gone.
        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(["The Left Hand of Darkness", "Typed by hand"], await ListedAsync());
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM intake.import_rows WHERE import_id = @id", importId));

        // Again: the same answer, and nothing more happens.
        Assert.Equal(undone.ToString(), (await UndoAsync(libraryId, importId, preview)).ToString());
        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(undone.ToString(), (await ImportsAsync(libraryId))[0].ToString());
        await RefuseAsync(HttpMethod.Get, Undo(libraryId, importId), null, HttpStatusCode.Conflict, "import_undone");
        await RefuseAsync(HttpMethod.Post, Imports(libraryId), Body(importId, rows), HttpStatusCode.Conflict, "import_undone");

        // The same file can be imported again.
        var again = Guid.NewGuid();
        await ImportAsync(libraryId, again, rows);
        Assert.Equal(
            "books 4, readings 4, ratings 2, notes 3, toRead 3, categories 1, returnsToList 1",
            Counts(await PreviewAsync(libraryId, again)));
        await UndoAsync(libraryId, again, await PreviewAsync(libraryId, again));
        Assert.Equal(before, await SnapshotAsync());

        // An app that names no import adds the books, and nothing is remembered.
        await ImportAsync(libraryId, null, rows[..1]);
        Assert.Equal(2, (await ImportsAsync(libraryId)).GetArrayLength());
    }

    private async Task WhatWasTouchedStaysWholeAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Used");
        await ExecuteAsync(
            "INSERT INTO libraries.library_memberships (library_id, account_id, role, joined_at) VALUES (@id, @other, 'Editor', NOW())",
            libraryId);
        JsonElement location = await SendOkAsync(HttpMethod.Post, $"/api/v1/libraries/{libraryId:D}/locations",
            new { name = "Shelf", kind = "Shelf" });
        string[] reasons =
        [
            "Details", "Details", "Cover", "Copy", "Copy", "Copy", "Copy", "Categories", "Reading", "Reading",
            "Reading", "Reading", "Reading", "ToRead", "ToRead", "InUse", "InUse", "InUse",
        ];
        object[] rows =
        [
            .. Enumerable.Range(0, reasons.Length).Select(index => Row(
                $"u{index}", $"Touched {index:00}", $"Author {index:00}", status: index == 13 ? "ToRead" : "Finished",
                stars: 3, notes: ["A note"], categories: ["Imported"], place: index == 5 ? "Archive" : "Shelf")),
            Row("u90", "Untouched", "Nobody", status: "Finished", stars: 2, categories: ["Imported", "Alone"]),
            Row("u91", "Wanted", "Nobody", place: "None", status: "ToRead"),
        ];
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId, rows);
        Dictionary<string, Held> books = await ReadBooksAsync(libraryId);
        Held At(int index) => books[$"Touched {index:00}"];
        string Copy(int index) => $"/api/v1/libraries/{libraryId:D}/copies/{At(index).CopyId:D}";
        string Entry(int index) => BookPath(libraryId, At(index).EntryId);

        await SendOkAsync(HttpMethod.Put, Entry(0),
            new { expectedRevision = 1, title = "Touched 00", authors = Names("Author 00"), pageCount = 200 });
        await SendOkAsync(HttpMethod.Post, $"/api/v1/libraries/{libraryId:D}/authors/rename",
            new { names = Names("Author 01"), newName = "Another Name" });
        await SendOkAsync(HttpMethod.Put, Entry(2) + "/cover/design?expectedRevision=0", new { design = "rules:5" });
        await SendOkAsync(HttpMethod.Put, Copy(3), new { expectedRevision = 1, locationId = Id(location) });
        await SendOkAsync(HttpMethod.Post, Copy(4) + "/archive", new { expectedRevision = 1 });
        // It came into the archive with the import and was taken out since.
        await SendOkAsync(HttpMethod.Post, Copy(5) + "/restore", new { expectedRevision = 2 });
        await ExecuteAsync(
            """
            INSERT INTO libraries.copies (id, library_id, catalog_entry_id, catalog_format, created_by_account_id,
                creation_request_id, request_fingerprint, medium, state, hide_from_public, revision, created_at, updated_at)
            SELECT gen_random_uuid(), library_id, catalog_entry_id, catalog_format, created_by_account_id,
                gen_random_uuid(), request_fingerprint, medium, 'Active', FALSE, 1, NOW(), NOW()
            FROM libraries.copies WHERE id = @id
            """,
            At(6).CopyId);
        await SendOkAsync(HttpMethod.Put, Entry(7) + "/categories", new { names = Names("Imported", "Mine") });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{At(8).WorkId:D}", new { stars = 5, expectedRevision = 1 });
        Guid noteId = (await GuidsAsync("SELECT id FROM reading.notes WHERE work_id = @id", At(9).WorkId))[0];
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{noteId:D}",
            new { workId = At(9).WorkId, text = "Said better", expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{Guid.CreateVersion7():D}",
            new { workId = At(10).WorkId, text = "One more" });
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new { targetKind = "LibraryCatalogEntry", targetId = At(11).EntryId });
        Guid readingId = (await GuidsAsync("SELECT id FROM reading.readings WHERE work_id = @id", At(12).WorkId))[0];
        await SendOkAsync(HttpMethod.Post, "/api/v1/reading-sessions",
            new { readingId, timeZoneId = "Europe/Istanbul", utcOffsetMinutes = 180 });
        JsonElement entry = (await EntriesAsync()).EnumerateArray().Single(item => Title(item) == "Touched 13");
        await SendOkAsync(HttpMethod.Put, $"/api/v1/to-read/entries/{Id(entry):D}/note",
            new { note = "First", expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries",
            new { targetKind = "LibraryCatalogEntry", targetId = At(14).EntryId });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{At(15).WorkId:D}", new { stars = 1 }, editor);
        await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries",
            new { targetKind = "LibraryCatalogEntry", targetId = At(16).EntryId }, editor);
        await SendOkAsync(HttpMethod.Post, Entry(17) + "/promote", null);

        JsonElement preview = await PreviewAsync(libraryId, importId);
        Assert.Equal(
            reasons.Select((reason, index) => $"Touched {index:00}: {reason}"),
            preview.GetProperty("kept").EnumerateArray()
                .Select(item => $"{Title(item)}: {item.GetProperty("reason").GetString()}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(reasons.Length, preview.GetProperty("keptCount").GetInt32());
        // The category of the books that stay stays with them.
        Assert.Equal(
            "books 1, readings 1, ratings 1, notes 0, toRead 1, categories 1, returnsToList 0",
            Counts(preview));
        string[] before = await SnapshotAsync();
        JsonElement undone = await UndoAsync(libraryId, importId, preview);
        Assert.Equal(reasons.Length, undone.GetProperty("keptCount").GetInt32());

        // Nothing but the untouched book, its records and the wanted one went.
        string[] after = await SnapshotAsync();
        Assert.Empty(after.Except(before));
        string[] gone = [.. before.Except(after).Select(line => line.Split(' ', 2)[0]).Order(StringComparer.Ordinal)];
        Assert.Equal(
            [
                "catalog.contributor_names", "catalog.contributors", "catalog.editions", "catalog.library_editions",
                "catalog.work_contributions", "catalog.work_titles", "catalog.works", "libraries.book_categories",
                "libraries.book_categories", "libraries.categories", "libraries.copies", "planning.list_entries",
                "reading.attempts", "reading.ratings", "reading.readings",
            ],
            gone);
        Assert.Equal(["Touched 13", "Touched 14"], await ListedAsync(title => title.StartsWith("Touched", StringComparison.Ordinal)));
    }

    private async Task EntriesOfOneBookStayTogetherAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Twice");
        object[] rows =
        [
            Row("a", "Momo", "Michael Ende", isbn: "9783522202558"),
            Row("b", "Momo (Sonderausgabe)", "Michael Ende", isbn: "9783522202558", status: "Finished", stars: 5),
        ];
        var first = Guid.NewGuid();
        await ImportAsync(libraryId, first, rows);
        // The second entry completed the book of the first.
        Assert.Equal(
            "books 1, readings 1, ratings 1, notes 0, toRead 0, categories 0, returnsToList 0",
            Counts(await PreviewAsync(libraryId, first)));
        Guid workId = (await ReadBooksAsync(libraryId)).Values.Single().WorkId;
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{workId:D}", new { stars = 4, expectedRevision = 1 });
        JsonElement preview = await PreviewAsync(libraryId, first);
        Assert.Equal(2, preview.GetProperty("keptCount").GetInt32());
        // With nothing to remove there is nothing to confirm.
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, first), Confirmation(preview), HttpStatusCode.Conflict, "import_changed");

        // A later import that added to the book is use as well.
        Guid another = await CreateLibraryAsync("Later");
        var earlier = Guid.NewGuid();
        var later = Guid.NewGuid();
        await ImportAsync(another, earlier, [Row("c", "Krabat", "Otfried Preußler", isbn: "9783522202275")]);
        await ImportAsync(another, later, [Row("d", "Krabat", "Otfried Preußler", isbn: "9783522202275", stars: 5)]);
        Assert.Equal(1, (await PreviewAsync(another, earlier)).GetProperty("keptCount").GetInt32());
        await UndoAsync(another, later, await PreviewAsync(another, later));
        await UndoAsync(another, earlier, await PreviewAsync(another, earlier));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", another));
    }

    private async Task WhatTheReaderTookAwayKeepsNothingAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Tidied");
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId,
        [
            Row("t1", "Tidied book", "Somebody", stars: 4, categories: ["Passing"]),
            Row("t2", "Tidied wish", "Somebody", place: "None", status: "ToRead"),
        ]);
        Held book = (await ReadBooksAsync(libraryId)).Values.Single();
        await SendOkAsync(HttpMethod.Delete, $"/api/v1/work-ratings/{book.WorkId:D}?expectedRevision=1", null);
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, book.EntryId) + "/categories", new { names = Array.Empty<string>() });
        JsonElement entry = (await EntriesAsync()).EnumerateArray().Single(item => Title(item) == "Tidied wish");
        await SendOkAsync(HttpMethod.Post, $"/api/v1/to-read/entries/{Id(entry):D}/remove", new { expectedRevision = 1 });
        JsonElement preview = await PreviewAsync(libraryId, importId);
        Assert.Equal(0, preview.GetProperty("keptCount").GetInt32());
        Assert.Equal(
            "books 1, readings 0, ratings 0, notes 0, toRead 0, categories 1, returnsToList 0",
            Counts(preview));
        await UndoAsync(libraryId, importId, preview);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM planning.list_entries WHERE id = @id", Id(entry)));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.categories WHERE library_id = @id", libraryId));
    }

    private async Task CategoriesThatWereArrangedStayAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Arranged");
        string categories = $"/api/v1/libraries/{libraryId:D}/categories";
        Guid own = Id(await SendOkAsync(HttpMethod.Post, categories, new { name = "Own" }));
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId,
            [Row("g1", "Sorted", "Somebody", categories: ["Alone", "Above", "Moved", "Renamed"])]);
        Dictionary<string, Guid> made = (await SendOkAsync(HttpMethod.Get, categories, null))
            .GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("name").GetString()!, Id);
        await SendOkAsync(HttpMethod.Post, categories, new { name = "Below", parentId = made["Above"] });
        await SendOkAsync(HttpMethod.Put, $"{categories}/{made["Moved"]:D}", new { name = "Moved", parent = new { id = own } });
        await SendOkAsync(HttpMethod.Put, $"{categories}/{made["Renamed"]:D}", new { name = "Better" });
        JsonElement preview = await PreviewAsync(libraryId, importId);
        Assert.Equal(
            "books 1, readings 0, ratings 0, notes 0, toRead 0, categories 1, returnsToList 0",
            Counts(preview));
        await UndoAsync(libraryId, importId, preview);
        Assert.Equal(
            ["Above", "Below", "Better", "Moved", "Own"],
            await LinesAsync("SELECT name::text FROM libraries.categories WHERE library_id = @id ORDER BY 1", libraryId));
    }

    private async Task AChangeAfterThePreviewStopsEverythingAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Meanwhile");
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId,
            [Row("m1", "First", "Somebody", stars: 4), Row("m2", "Second", "Somebody", stars: 4)]);
        JsonElement old = await PreviewAsync(libraryId, importId);
        Guid workId = (await ReadBooksAsync(libraryId))["Second"].WorkId;
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{workId:D}", new { stars = 1, expectedRevision = 1 });
        string[] before = await SnapshotAsync();
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), Confirmation(old), HttpStatusCode.Conflict, "import_changed");
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), new { confirmationToken = "" }, HttpStatusCode.Conflict, "import_changed");
        Assert.Equal(before, await SnapshotAsync());
        JsonElement undone = await UndoAsync(libraryId, importId, await PreviewAsync(libraryId, importId));
        Assert.Equal(1, undone.GetProperty("keptCount").GetInt32());
        Assert.Equal(["Second"], (await ReadBooksAsync(libraryId)).Keys);
    }

    private async Task AChangeInThatVeryMomentStopsEverythingAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Very moment");
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId, [Row("v1", "Moment", "Somebody", stars: 4, notes: ["Kept"])]);
        JsonElement preview = await PreviewAsync(libraryId, importId);
        Guid copyId = (await ReadBooksAsync(libraryId)).Values.Single().CopyId;
        string[] before = await SnapshotAsync();

        // Somebody is changing the copy: the undo has looked at it as it was and
        // waits for the change before it can remove it.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlTransaction change = await connection.BeginTransactionAsync(Cancellation);
        await using (var command = new NpgsqlCommand(
            "UPDATE libraries.copies SET note = 'Lent to Ayşe', revision = 2, updated_at = NOW() WHERE id = @id",
            connection,
            change))
        {
            command.Parameters.AddWithValue("id", copyId);
            await command.ExecuteNonQueryAsync(Cancellation);
        }
        Task refused = RefuseAsync(
            HttpMethod.Post, Undo(libraryId, importId), Confirmation(preview), HttpStatusCode.Conflict, "import_changed");
        while ((await LinesAsync(
            "SELECT 'waits' FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE 'DELETE%copies%'")).Length == 0)
        {
            Assert.False(refused.IsCompleted);
            await Task.Delay(50, Cancellation);
        }
        await change.CommitAsync(Cancellation);
        await refused;
        string changed = Assert.Single((await SnapshotAsync()).Except(before));
        Assert.Contains("Lent to Ayşe", changed, StringComparison.Ordinal);
        Assert.Equal(before.Length, (await SnapshotAsync()).Length);
    }

    private async Task TwoRequestsAtOnceUndoItOnceAsync()
    {
        Guid libraryId = await CreateLibraryAsync("At once");
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId, [Row("o1", "Once", "Somebody", status: "Finished")]);
        JsonElement preview = await PreviewAsync(libraryId, importId);
        JsonElement[] answers = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => UndoAsync(libraryId, importId, preview)));
        Assert.Single(answers.Select(answer => answer.ToString()).Distinct());
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private async Task OnlyWhoImportedMayUndoAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Shared");
        await ExecuteAsync(
            "INSERT INTO libraries.library_memberships (library_id, account_id, role, joined_at) VALUES (@id, @other, 'Editor', NOW())",
            libraryId);
        var importId = Guid.NewGuid();
        await ImportAsync(libraryId, importId, [Row("s1", "Shared book", "Somebody")]);
        JsonElement preview = await PreviewAsync(libraryId, importId);
        object confirmation = Confirmation(preview);

        // Another member, even one who may add books, neither sees nor undoes it,
        // and cannot add to it.
        Assert.Equal(0, (await SendOkAsync(HttpMethod.Get, Imports(libraryId), null, editor)).GetProperty("items").GetArrayLength());
        await RefuseAsync(HttpMethod.Get, Undo(libraryId, importId), null, HttpStatusCode.NotFound, "library_not_found", editor);
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), confirmation, HttpStatusCode.NotFound, "library_not_found", editor);
        await RefuseAsync(HttpMethod.Post, Imports(libraryId), Body(importId, [Row("s2", "Mine", null)]),
            HttpStatusCode.BadRequest, "import_invalid", editor);
        // Nor does it belong to another library.
        Guid other = await CreateLibraryAsync("Other");
        await RefuseAsync(HttpMethod.Get, Undo(other, importId), null, HttpStatusCode.NotFound, "library_not_found");
        await RefuseAsync(HttpMethod.Post, Imports(other), Body(importId, [Row("s3", "Elsewhere", null)]),
            HttpStatusCode.BadRequest, "import_invalid");

        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), confirmation,
            HttpStatusCode.BadRequest, "csrf_invalid", owner with { Csrf = "" });
        foreach ((HttpMethod method, string path) in new[]
                 {
                     (HttpMethod.Get, Imports(libraryId)),
                     (HttpMethod.Get, Undo(libraryId, importId)),
                     (HttpMethod.Post, Undo(libraryId, importId)),
                 })
        {
            using HttpResponseMessage signedOut = await RequestAsync(
                method, path, method == HttpMethod.Get ? null : confirmation, new Person(Guid.Empty, "", ""));
            Assert.False(signedOut.IsSuccessStatusCode);
        }

        // Whoever may no longer change the library may not undo either.
        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer' WHERE library_id = @id", libraryId);
        await RefuseAsync(HttpMethod.Get, Imports(libraryId), null, HttpStatusCode.Forbidden, "import_forbidden");
        await RefuseAsync(HttpMethod.Get, Undo(libraryId, importId), null, HttpStatusCode.Forbidden, "import_forbidden");
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), confirmation, HttpStatusCode.Forbidden, "import_forbidden");
        await ExecuteAsync("DELETE FROM libraries.library_memberships WHERE library_id = @id", libraryId);
        await RefuseAsync(HttpMethod.Get, Imports(libraryId), null, HttpStatusCode.NotFound, "library_not_found");
        await RefuseAsync(HttpMethod.Post, Undo(libraryId, importId), confirmation, HttpStatusCode.NotFound, "library_not_found");
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private static object Row(
        string sourceId,
        string title,
        string? author,
        string? isbn = null,
        string place = "Shelf",
        string? status = null,
        string? finishedOn = null,
        decimal? stars = null,
        string[]? notes = null,
        string[]? categories = null) => new
        {
            sourceId,
            book = new
            {
                title,
                authors = author is null ? null : new[] { author },
                isbn,
                format = "Print",
                copyMedium = "Physical",
            },
            place,
            status,
            finishedOn,
            stars,
            notes,
            categories,
        };

    private static string[] Names(params string[] names) => names;

    private static object Body(Guid? importId, object[] rows) => new { source = "goodreads", rows, importId };

    private static object Confirmation(JsonElement preview) =>
        new { confirmationToken = preview.GetProperty("confirmationToken").GetString() };

    private static string Imports(Guid libraryId) => $"/api/v1/libraries/{libraryId:D}/book-imports";

    private static string Undo(Guid libraryId, Guid importId) => $"{Imports(libraryId)}/{importId:D}/undo";

    private static string BookPath(Guid libraryId, Guid entryId) =>
        $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}";

    private static string Title(JsonElement item) => item.GetProperty("title").GetString()!;

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private static Guid Entry(JsonElement item) => item.GetProperty("catalogEntryId").GetGuid();

    private static string Counts(JsonElement preview) => string.Join(", ", preview.GetProperty("removes")
        .EnumerateObject().Select(count => $"{count.Name} {count.Value.GetInt32()}"));

    private async Task ImportAsync(Guid libraryId, Guid? importId, object[] rows, bool isRepeated = false)
    {
        JsonElement items = (await SendOkAsync(HttpMethod.Post, Imports(libraryId), Body(importId, rows))).GetProperty("items");
        // A row the server knows from elsewhere would make a test check nothing.
        Assert.All(items.EnumerateArray(), item =>
        {
            Assert.Contains(item.GetProperty("status").GetString(), Names("New", "Existing"));
            Assert.True(isRepeated || item.GetProperty("adds").GetArrayLength() > 0, item.ToString());
        });
    }

    private async Task<JsonElement> ImportsAsync(Guid libraryId) =>
        (await SendOkAsync(HttpMethod.Get, Imports(libraryId), null)).GetProperty("items");

    private Task<JsonElement> PreviewAsync(Guid libraryId, Guid importId) =>
        SendOkAsync(HttpMethod.Get, Undo(libraryId, importId), null);

    private Task<JsonElement> UndoAsync(Guid libraryId, Guid importId, JsonElement preview) =>
        SendOkAsync(HttpMethod.Post, Undo(libraryId, importId), Confirmation(preview));

    private async Task<JsonElement> EntriesAsync() =>
        (await SendOkAsync(HttpMethod.Get, "/api/v1/to-read", null)).GetProperty("items");

    private async Task<string[]> ListedAsync(Func<string, bool>? which = null) =>
        [.. (await EntriesAsync()).EnumerateArray().Select(Title).Where(which ?? (_ => true))];

    private async Task<Guid> CreateLibraryAsync(string name) =>
        Id(await SendOkAsync(HttpMethod.Post, "/api/v1/libraries", new { name }));

    private Task<JsonElement> AddBookAsync(Guid libraryId, string title, string author, string isbn) =>
        SendOkAsync(HttpMethod.Post, $"/api/v1/libraries/{libraryId:D}/books",
            new { title, authors = new[] { author }, isbn, format = "Print", copyMedium = "Physical" });

    private async Task<JsonElement> SendOkAsync(
        HttpMethod method,
        string path,
        object? body,
        Person? who = null)
    {
        using HttpResponseMessage response = await RequestAsync(method, path, body, who);
        string text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task RefuseAsync(
        HttpMethod method,
        string path,
        object? body,
        HttpStatusCode status,
        string code,
        Person? who = null)
    {
        using HttpResponseMessage response = await RequestAsync(method, path, body, who);
        Assert.Equal(status, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        Assert.Equal($"legivum.intake.{code}", problem.GetProperty("code").GetString());
    }

    private async Task<HttpResponseMessage> RequestAsync(
        HttpMethod method,
        string path,
        object? body,
        Person? who = null)
    {
        who ??= owner;
        using var request = new HttpRequestMessage(method, path)
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Cookie", who.Cookie);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", who.Csrf);
        return await client.SendAsync(request, Cancellation);
    }

    // Every row of every table that holds books and readings. Two things may
    // differ after an undo: how often a list changed, and the steps of an entry
    // that left the list and came back.
    private async Task<string[]> SnapshotAsync()
    {
        string[] tables = await LinesAsync(
            """
            SELECT schemaname || '.' || tablename FROM pg_tables
            WHERE schemaname IN ('catalog', 'libraries', 'reading', 'planning', 'media') ORDER BY 1
            """);
        var lines = new List<string>();
        foreach (string table in tables)
        {
            string row = table is "planning.lists" or "planning.list_entries"
                ? "(to_jsonb(r) - 'revision' - 'updated_at' - 'position')::text"
                : "to_jsonb(r)::text";
            lines.AddRange(await LinesAsync($"SELECT '{table} ' || {row} FROM {table} r ORDER BY 1"));
        }
        return [.. lines];
    }

    private async Task<Dictionary<string, Held>> ReadBooksAsync(Guid libraryId)
    {
        string[] lines = await LinesAsync(
            """
            SELECT edition.printed_title || '|' || copy.id || '|' || copy.catalog_entry_id || '|' || edition.work_id
            FROM libraries.copies copy
            JOIN catalog.library_editions binding ON binding.id = copy.catalog_entry_id
            JOIN catalog.editions edition ON edition.id = binding.edition_id
            WHERE copy.library_id = @id
            """,
            libraryId);
        return lines.Select(line => line.Split('|')).ToDictionary(
            part => part[0],
            part => new Held(Guid.Parse(part[1]), Guid.Parse(part[2]), Guid.Parse(part[3])));
    }

    private async Task<int> CountAsync(string sql, Guid id) =>
        int.Parse((await LinesAsync($"SELECT ({sql})::text", id))[0], CultureInfo.InvariantCulture);

    private async Task<Guid[]> GuidsAsync(string sql, Guid id) =>
        [.. (await LinesAsync($"SELECT found.id::text FROM ({sql}) found", id)).Select(Guid.Parse)];

    private async Task<string[]> LinesAsync(string sql, Guid? id = null)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id ?? Guid.Empty);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Cancellation);
        var lines = new List<string>();
        while (await reader.ReadAsync(Cancellation))
        {
            lines.Add(reader.GetString(0));
        }
        return [.. lines];
    }

    private async Task ExecuteAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("other", editor.Id);
        Assert.NotEqual(0, await command.ExecuteNonQueryAsync(Cancellation));
    }

    private async Task<Person> CompleteSetupAsync()
    {
        string credential = await factory.IssueSetupCredentialAsync(Cancellation);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Importer", password = "correct horse battery staple 2026" },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        return new Person(
            body.GetProperty("accountId").GetGuid(),
            string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])),
            body.GetProperty("csrfToken").GetString()!);
    }

    private async Task<Person> CreateEditorAsync()
    {
        var accountId = Guid.CreateVersion7();
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO identity.accounts
                    (id, username, normalized_username, status, is_instance_admin, security_stamp, created_at, updated_at)
                VALUES (@account, 'ImportEditor', 'IMPORTEDITOR', 'Active', FALSE, @stamp, NOW(), NOW());
                INSERT INTO identity.web_sessions
                    (id, account_id, security_stamp, token_hash, token_version, device_label,
                     created_at, last_seen_at, idle_expires_at, absolute_expires_at)
                VALUES (gen_random_uuid(), @account, @stamp, @hash, 1, 'Web',
                     NOW(), NOW(), NOW() + interval '30 days', NOW() + interval '90 days');
                """,
                connection);
            command.Parameters.AddWithValue("account", accountId);
            command.Parameters.AddWithValue("stamp", Guid.NewGuid());
            command.Parameters.AddWithValue("hash", SHA256.HashData(secret));
            await command.ExecuteNonQueryAsync(Cancellation);
        }
        string session = $"legivum_session=v1.{WebEncoders.Base64UrlEncode(secret)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", session);
        using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string antiforgery = response.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("legivum_antiforgery=", StringComparison.Ordinal)).Split(';', 2)[0];
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        return new Person(accountId, $"{session}; {antiforgery}", body.GetProperty("csrfToken").GetString()!);
    }

    private sealed record Person(Guid Id, string Cookie, string Csrf);

    private sealed record Held(Guid CopyId, Guid EntryId, Guid WorkId);
}
