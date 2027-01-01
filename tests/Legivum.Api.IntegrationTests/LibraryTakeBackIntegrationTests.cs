using System.Net;
using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryTakeBackIntegrationTests(IdentityAccessWebApplicationFactory factory)
    : LibraryTakeBackTestBase(factory)
{
    private static readonly DateTimeOffset Then = new(2024, 3, 5, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TakeBack_RemovesEverythingTheCopyingMade_AndNothingElse()
    {
        // At the server before: a library with a book that is read and listed.
        Guid home = await CreateLibraryAsync("Home", null);
        Held solaris = await AddBookAsync(home, "Solaris", await AddPlaceAsync(home, "Shelf"));
        await ReadAsync(solaris);
        await UploadAsync(home, solaris, 0);
        await ListAsync(solaris);
        await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries", new { title = "Typed by hand" });
        string[] before = await SnapshotAsync();

        var phoneCopyId = Guid.NewGuid();
        var key = Guid.NewGuid();
        // The IDs of the phone; they are the same when it copies once more.
        var read = new Read(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        for (int round = 0; round < 2; round++)
        {
            Guid libraryId = await CreateLibraryAsync("Phone", phoneCopyId, key);
            // Sent again after a lost answer: the same library, unless it says
            // something else.
            Assert.Equal(libraryId, await CreateLibraryAsync("Phone", phoneCopyId, key));
            using (HttpResponseMessage different = await RequestAsync(
                HttpMethod.Post, "/api/v1/libraries", new { name = "Phone", phoneCopyId = Guid.NewGuid() }, key: key))
            {
                Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
            }
            await CopyAsync(libraryId, read);

            string[] copied = await SnapshotAsync();
            Dictionary<string, object?> known = await RememberAsync(libraryId);
            JsonElement preview = await PreviewAsync(libraryId, known);
            // Looking changes nothing.
            Assert.Equal(copied, await SnapshotAsync());
            Assert.Null(StaysBecause(Outcome(preview)));
            Assert.Equal(0, Outcome(preview).GetProperty("keptCount").GetInt32());
            Assert.Equal(
                "books 4, photos 2, readings 2, sessions 2, ratings 1, notes 1, toRead 1, places 3",
                Counts(Outcome(preview)));
            JsonElement done = await TakeBackAsync(libraryId, known, preview);
            Assert.Equal(Outcome(preview).ToString(), done.ToString());

            // Row by row in every table: what was here is as it was, the rest is gone.
            Assert.Equal(before, await SnapshotAsync());
            Assert.Equal(
                (round + 1) * 2,
                await CountAsync("SELECT count(*) FROM media.cover_objects WHERE state = 'PendingDelete'", Guid.Empty));
            // The other devices of the account are told.
            Assert.Equal(1, await CountAsync(
                "SELECT count(*) FROM libraries.library_change_journal WHERE library_id = @id AND state = 'Removed'",
                libraryId));
            await RefuseAsync(HttpMethod.Post, TakeBack(libraryId), Confirm(known, preview),
                HttpStatusCode.NotFound, "intake.library_not_found");
        }
    }

    // Everything a phone can hold: nested places, an archived book, one whose
    // details were mended in a second round, a moved one, photos, a design,
    // progress, and things that lie in the trash.
    private async Task CopyAsync(Guid libraryId, Read read)
    {
        Guid room = await AddPlaceAsync(libraryId, "Room");
        Guid shelf = await AddPlaceAsync(libraryId, "Shelf", room);
        Guid board = await AddPlaceAsync(libraryId, "Board", shelf);
        Held first = await AddBookAsync(libraryId, "First", board, Then);
        Held second = await AddBookAsync(libraryId, "Second", shelf, Then.AddDays(1));
        Held third = await AddBookAsync(libraryId, "Third", null, Then.AddDays(2));
        await AddBookAsync(libraryId, "Fourth", room, DateTimeOffset.UtcNow.AddDays(2));
        await SendOkAsync(HttpMethod.Put, CopyPath(libraryId, second), new { expectedRevision = 1, locationId = board });
        await SendOkAsync(HttpMethod.Post, CopyPath(libraryId, third) + "/archive", new { expectedRevision = 1 });
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, third),
            new { expectedRevision = 1, title = "Third, mended", authors = Names("Somebody else", "And another") });
        await UploadAsync(libraryId, first, 0);
        await UploadAsync(libraryId, first, 1, spine: true);
        await SendOkAsync(HttpMethod.Put, BookPath(libraryId, second) + "/cover/design?expectedRevision=0", new { design = "rules:5" });

        string attempt = $"/api/v1/reading-attempts/{read.AttemptId:D}";
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = first.EntryId,
            copyId = first.CopyId,
            startedOn = "2024-03-06",
            readingId = read.ReadingId,
            attemptId = read.AttemptId,
        });
        await SendOkAsync(HttpMethod.Post, attempt + "/progress", new { expectedRevision = 1, unit = "Page", value = 40, occurredAt = Then.AddDays(1) });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/sync/operations/{Guid.CreateVersion7():D}/reading-progress",
            new { readingAttemptId = read.AttemptId, expectedRevision = 2, unit = "Page", value = 80, observedAt = Then.AddDays(2) });
        await SendOkAsync(HttpMethod.Put, attempt + "/status", new { expectedRevision = 3, status = "Completed", finishedOn = "2024-03-09" });
        var trashed = Guid.CreateVersion7();
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = first.EntryId,
            status = "Completed",
            attemptId = trashed,
        });
        await SendOkAsync(HttpMethod.Post, $"/api/v1/reading-attempts/{trashed:D}/trash", new { expectedRevision = 2 });
        for (int index = 0; index < 2; index++)
        {
            var sessionId = Guid.CreateVersion7();
            await SendOkAsync(HttpMethod.Post, "/api/v1/reading-sessions/completed", new
            {
                sessionId,
                readingId = read.ReadingId,
                startedAt = Then.AddDays(1 + index),
                endedAt = Then.AddDays(1 + index).AddMinutes(30),
                timeZoneId = "Europe/Istanbul",
                utcOffsetMinutes = 180,
            });
            if (index == 1)
            {
                await SendOkAsync(HttpMethod.Post, $"/api/v1/reading-sessions/{sessionId:D}/trash", new { expectedRevision = 1 });
            }
        }
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{first.WorkId:D}", new { stars = 4.5 });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{read.NoteId:D}",
            new { workId = first.WorkId, text = "Then", writtenAt = Then.AddDays(3) });
        await ListAsync(second);
        await TimesAreKeptAsync(libraryId, read);
    }

    private async Task TimesAreKeptAsync(Guid libraryId, Read read)
    {
        string times = $"/api/v1/readings/{read.ReadingId:D}/times";
        JsonElement reading = await SendOkAsync(HttpMethod.Put, times,
            new { createdAt = new DateTimeOffset(2024, 3, 6, 21, 0, 0, TimeSpan.FromHours(3)), updatedAt = Then.AddDays(4) });
        Assert.Equal(Then.AddDays(1).AddMinutes(-30), reading.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(Then.AddDays(4), reading.GetProperty("updatedAt").GetDateTimeOffset());
        await RefuseAsync(HttpMethod.Put, times, new { createdAt = Then.AddDays(1), updatedAt = Then },
            HttpStatusCode.BadRequest, "reading.invalid_request");
        // Somebody else's reading is none at all.
        await RefuseAsync(HttpMethod.Put, times, new { createdAt = Then, updatedAt = Then },
            HttpStatusCode.NotFound, "reading.not_found", Other);
        Assert.Equal(
            Then.AddDays(3),
            (await SendOkAsync(HttpMethod.Get, "/api/v1/reading-notes", null)).GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("note"))
                .Single(note => Id(note) == read.NoteId).GetProperty("createdAt").GetDateTimeOffset());

        // Newest first, as on the phone; a clock that runs ahead counts as now.
        JsonElement[] books =
        [
            .. (await SendOkAsync(HttpMethod.Get, LibraryPath(libraryId) + "/books", null))
                .GetProperty("items").EnumerateArray(),
        ];
        Assert.True(books.Length >= 3, $"{books.Length} books");
        Assert.Equal("Fourth", books[0].GetProperty("title").GetString());
        Assert.InRange(books[0].GetProperty("createdAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
        Assert.Equal(Then, books.Single(book => book.GetProperty("title").GetString() == "First").GetProperty("createdAt").GetDateTimeOffset());

        // A later change of the reading moves its time again, as any change does.
        await SendOkAsync(HttpMethod.Put, times, new { createdAt = Then, updatedAt = DateTimeOffset.UtcNow.AddYears(1) });
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM reading.readings WHERE id = @id AND updated_at <= NOW()", read.ReadingId));
        await SendOkAsync(HttpMethod.Put, times, new { createdAt = Then, updatedAt = Then.AddDays(4) });
    }
}
