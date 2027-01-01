using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryTakeBackUseIntegrationTests(IdentityAccessWebApplicationFactory factory)
    : LibraryTakeBackTestBase(factory)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task TakeBack_KeepsWhatSomebodyChangedOrUsedSince()
    {
        await WhatWasTouchedStaysWholeAsync();
        await WhatTheReaderTookAwayKeepsNothingAsync();
        await TheLibraryStaysForWhatIsNewInItAsync();
    }

    private async Task WhatWasTouchedStaysWholeAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Used");
        await JoinAsync(libraryId, "Editor");
        Guid room = await AddPlaceAsync(libraryId, "Room");
        Guid shelf = await AddPlaceAsync(libraryId, "Shelf", room);
        Guid left = await AddPlaceAsync(libraryId, "Left", room);
        Guid unused = await AddPlaceAsync(libraryId, "Unused");
        string[] reasons =
        [
            "Details", "Details", "Cover", "Cover", "Copy", "Copy", "Categories",
            "Reading", "Reading", "Reading", "Reading", "Reading", "Reading", "Reading", "Reading",
            "ToRead", "ToRead", "InUse", "InUse", "InUse", "InUse", "InUse",
        ];
        var books = new List<Held>();
        var reads = new List<Read>();
        for (int index = 0; index < reasons.Length; index++)
        {
            books.Add(await AddBookAsync(libraryId, $"Touched {index:00}", index == 4 ? left : null));
            reads.Add(await ReadAsync(books[index]));
        }
        await UploadAsync(libraryId, books[3], 0);
        Guid listed = await ListAsync(books[15]);
        Held untouched = await AddBookAsync(libraryId, "Untouched", unused);
        await ReadAsync(untouched);
        await UploadAsync(libraryId, untouched, 0);
        await ListAsync(untouched);
        Dictionary<string, object?> known = await RememberAsync(libraryId);

        // From here on it is another device, another member or another library.
        string Attempt(int index) => $"/api/v1/reading-attempts/{reads[index].AttemptId:D}";
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, books[0]),
            new { expectedRevision = 1, title = "Touched 00", authors = Names("Author of Touched 00"), pageCount = 200 });
        await SendOkAsync(HttpMethod.Post, LibraryPath(libraryId) + "/authors/rename",
            new { names = Names("Author of Touched 01"), newName = "Another Name" }, Other);
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, books[2]) + "/cover/design?expectedRevision=0", new { design = "rules:5" });
        await UploadAsync(libraryId, books[3], 1);
        // Moved by a member: its old place stays as well, for the history.
        await SendOkAsync(HttpMethod.Put, CopyPath(libraryId, books[4]), new { expectedRevision = 1, locationId = shelf }, Other);
        await SendOkAsync(HttpMethod.Post, CopyPath(libraryId, books[5]) + "/archive", new { expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, books[6]) + "/categories", new { names = Names("Mine") });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{books[7].WorkId:D}", new { stars = 5, expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{reads[8].NoteId:D}",
            new { workId = books[8].WorkId, text = "Said better", expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{Guid.CreateVersion7():D}",
            new { workId = books[9].WorkId, text = "One more" });
        // A later reading.
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new { targetKind = "LibraryCatalogEntry", targetId = books[10].EntryId });
        await SendOkAsync(HttpMethod.Post, "/api/v1/reading-sessions",
            new { readingId = reads[11].ReadingId, timeZoneId = "Europe/Istanbul", utcOffsetMinutes = 180 });
        await SendOkAsync(HttpMethod.Post, Attempt(12) + "/history",
            new { expectedRevision = 2, status = "Completed", startedOn = (string?)null, finishedOn = "2020-01-02" });
        await SendOkAsync(HttpMethod.Post, Attempt(13) + "/reopen", new { expectedRevision = 2 });
        await SendOkAsync(HttpMethod.Post, Attempt(13) + "/progress", new { expectedRevision = 3, unit = "Page", value = 12 });
        await SendOkAsync(HttpMethod.Post, Attempt(14) + "/trash", new { expectedRevision = 2 });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/to-read/entries/{listed:D}/note", new { note = "First", expectedRevision = 1 });
        await ListAsync(books[16]);
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{books[17].WorkId:D}", new { stars = 1 }, Other);
        await ListAsync(books[18], Other);
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new { targetKind = "LibraryCatalogEntry", targetId = books[19].EntryId }, Other);
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{Guid.CreateVersion7():D}",
            new { workId = books[20].WorkId, text = "Of a member" }, Other);
        await SendOkAsync(HttpMethod.Post, BookPath(libraryId, books[21]) + "/promote", null);
        await AddBookAsync(libraryId, "Added since", who: Other);

        JsonElement preview = await PreviewAsync(libraryId, known);
        JsonElement outcome = Outcome(preview);
        Assert.Equal(
            reasons.Select((reason, index) => $"Touched {index:00}: {reason}").Prepend("Added since: New"),
            outcome.GetProperty("kept").EnumerateArray()
                .Select(item => $"{item.GetProperty("title").GetString()}: {item.GetProperty("reason").GetString()}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(reasons.Length + 1, outcome.GetProperty("keptCount").GetInt32());
        Assert.Equal("Books", StaysBecause(outcome));
        Assert.Equal(
            "books 1, photos 1, readings 1, sessions 0, ratings 1, notes 1, toRead 1, places 1",
            Counts(outcome));
        string[] before = await SnapshotAsync();
        JsonElement done = await TakeBackAsync(libraryId, known, preview);
        Assert.Equal(outcome.ToString(), done.ToString());

        // Nothing but the untouched book, its records and its place went.
        string[] after = await SnapshotAsync();
        Assert.Empty(after.Except(before));
        Assert.Equal(
            [
                "catalog.contributor_names", "catalog.contributors", "catalog.editions", "catalog.library_editions",
                "catalog.work_contributions", "catalog.work_titles", "catalog.works", "libraries.copies",
                "libraries.locations", "media.book_covers", "media.cover_objects", "media.cover_operations",
                "planning.list_entries", "reading.attempts", "reading.notes", "reading.ratings", "reading.readings",
            ],
            before.Except(after).Select(line => line.Split(' ', 2)[0]).Order(StringComparer.Ordinal));

        // Again, as after a lost answer: nothing is left to do, whatever the token.
        JsonElement again = await TakeBackAsync(libraryId, known, preview);
        Assert.Equal(
            "books 0, photos 0, readings 0, sessions 0, ratings 0, notes 0, toRead 0, places 0",
            Counts(again));
        Assert.Equal(after, await SnapshotAsync());
    }

    private async Task WhatTheReaderTookAwayKeepsNothingAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Tidied");
        Held book = await AddBookAsync(libraryId, "Tidied");
        Read read = await ReadAsync(book);
        Guid entry = await ListAsync(book);
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        await SendOkAsync(HttpMethod.Delete, $"/api/v1/work-ratings/{book.WorkId:D}?expectedRevision=1", null);
        await SendOkAsync(HttpMethod.Delete, $"/api/v1/reading-notes/{read.NoteId:D}?expectedRevision=1", null);
        await SendOkAsync(HttpMethod.Post, $"/api/v1/to-read/entries/{entry:D}/remove", new { expectedRevision = 1 });
        JsonElement preview = await PreviewAsync(libraryId, known);
        Assert.Null(StaysBecause(Outcome(preview)));
        Assert.Equal(
            "books 1, photos 0, readings 1, sessions 0, ratings 0, notes 0, toRead 0, places 0",
            Counts(Outcome(preview)));
        await TakeBackAsync(libraryId, known, preview);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM planning.list_entries WHERE id = @id", entry));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.libraries WHERE id = @id", libraryId));
    }

    private async Task TheLibraryStaysForWhatIsNewInItAsync()
    {
        (string Reason, Func<Guid, Task> Use)[] uses =
        [
            ("Places", library => AddPlaceAsync(library, "New place")),
            ("Categories", library => SendOkAsync(HttpMethod.Post, LibraryPath(library) + "/categories", new { name = "New" })),
            ("Members", library => JoinAsync(library, "Viewer")),
            ("Invitations", library => SendOkAsync(HttpMethod.Post, LibraryPath(library) + "/invitations", new { role = "Viewer" })),
        ];
        foreach ((string reason, Func<Guid, Task> use) in uses)
        {
            Guid libraryId = await CopyLibraryAsync(reason);
            await AddBookAsync(libraryId, $"Alone in {reason}", await AddPlaceAsync(libraryId, "Old place"));
            Dictionary<string, object?> known = await RememberAsync(libraryId);
            await use(libraryId);
            JsonElement preview = await PreviewAsync(libraryId, known);
            Assert.Equal(reason, StaysBecause(Outcome(preview)));
            Assert.StartsWith("books 1,", Counts(Outcome(preview)), StringComparison.Ordinal);
            await TakeBackAsync(libraryId, known, preview);
            Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.libraries WHERE id = @id", libraryId));
            Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
        }

        // An invitation that was withdrawn, and an import that was undone, keep
        // nothing. Nor does a copying that stopped before its first book.
        Guid empty = await CopyLibraryAsync("Empty");
        JsonElement invitation = await SendOkAsync(HttpMethod.Post, LibraryPath(empty) + "/invitations", new { role = "Viewer" });
        await ExecuteAsync("UPDATE libraries.library_invitations SET revoked_at = NOW(), revision = revision + 1, updated_at = NOW() WHERE library_id = @id", empty);
        Assert.NotEqual(default, invitation);
        await ExecuteAsync(
            """
            INSERT INTO intake.imports (id, account_id, library_id, source, book_count, created_at, undone_at, kept_count)
            SELECT gen_random_uuid(), created_by_account_id, id, 'goodreads', 1, NOW(), NOW(), 0
            FROM libraries.libraries WHERE id = @id
            """,
            empty);
        var nothing = new { books = Array.Empty<object>() };
        JsonElement last = await PreviewAsync(empty, nothing);
        Assert.Null(StaysBecause(Outcome(last)));
        await TakeBackAsync(empty, nothing, last);
        Assert.Equal(0, await CountAsync(
            "SELECT (SELECT count(*) FROM libraries.libraries WHERE id = @id) + (SELECT count(*) FROM intake.imports WHERE library_id = @id)",
            empty));
    }
}
