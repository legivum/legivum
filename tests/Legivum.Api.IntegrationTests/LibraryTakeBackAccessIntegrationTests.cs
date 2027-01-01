using System.Net;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// That access keys are refused is checked for every endpoint at once in
// AccessKeyApiIntegrationTests.
public sealed class LibraryTakeBackAccessIntegrationTests(IdentityAccessWebApplicationFactory factory)
    : LibraryTakeBackTestBase(factory)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task TakeBack_IsForTheOwnerAndAllOrNothing()
    {
        await OnlyTheOwnerOfACopiedLibraryMayAsync();
        await BooksElsewhereAreNotReachedAsync();
        await BrokenRequestsAreRefusedAsync();
        await AChangeAfterThePreviewStopsEverythingAsync();
        await AChangeInThatVeryMomentStopsEverythingAsync(
            "UPDATE libraries.copies SET note = 'Lent to Ayşe', revision = 2, updated_at = NOW() WHERE id = @copy",
            "DELETE%copies%");
        await AChangeInThatVeryMomentStopsEverythingAsync(
            "UPDATE reading.attempts SET revision = revision + 1, updated_at = NOW() WHERE id = @attempt",
            "DELETE%attempts%");
        await TwoRequestsAtOnceAsync();
        await WhileABackupRunsNothingIsRemovedAsync();
    }

    private async Task OnlyTheOwnerOfACopiedLibraryMayAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Shared");
        await AddBookAsync(libraryId, "Shared book");
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        JsonElement preview = await PreviewAsync(libraryId, known);
        object confirmation = Confirm(known, preview);
        string[] before = await SnapshotAsync();

        await RefuseBothAsync(libraryId, known, confirmation, HttpStatusCode.NotFound, "intake.library_not_found", Other);
        await RefuseBothAsync(libraryId, known, confirmation, HttpStatusCode.BadRequest, "intake.csrf_invalid", Owner with { Csrf = "" });
        foreach (string path in new[] { TakeBack(libraryId), TakeBack(libraryId) + "/preview" })
        {
            using HttpResponseMessage signedOut = await RequestAsync(
                HttpMethod.Post, path, confirmation, new Person(Guid.Empty, "", ""));
            Assert.False(signedOut.IsSuccessStatusCode);
        }
        Assert.Equal(before, await SnapshotAsync());

        // Not even a member who runs the library.
        await JoinAsync(libraryId, "Admin");
        await RefuseBothAsync(libraryId, known, confirmation, HttpStatusCode.Forbidden, "intake.take_back_forbidden", Other);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));

        // A library made in any other way is never taken back, by its owner neither.
        Guid ordinary = await CreateLibraryAsync("Ordinary", null);
        await AddBookAsync(ordinary, "Ordinary book");
        Dictionary<string, object?> all = await RememberAsync(ordinary);
        await RefuseBothAsync(ordinary, all, new { copied = all, confirmationToken = "" },
            HttpStatusCode.Conflict, "intake.library_not_copied");
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", ordinary));
    }

    private async Task BooksElsewhereAreNotReachedAsync()
    {
        // The phone names a book and a place of an ordinary library.
        Guid ordinary = await CreateLibraryAsync("Elsewhere", null);
        Held book = await AddBookAsync(ordinary, "Out of reach", await AddPlaceAsync(ordinary, "Far shelf"));
        await ReadAsync(book);
        Dictionary<string, object?> known = await RememberAsync(ordinary);
        Guid libraryId = await CopyLibraryAsync("Reaching");
        string[] before = await SnapshotAsync();
        JsonElement preview = await PreviewAsync(libraryId, known);
        Assert.StartsWith("books 0, photos 0, readings 0,", Counts(Outcome(preview)), StringComparison.Ordinal);
        Assert.EndsWith("places 0", Counts(Outcome(preview)), StringComparison.Ordinal);
        await TakeBackAsync(libraryId, known, preview);
        // Only the empty library and its membership went.
        Assert.Equal(
            ["libraries.libraries", "libraries.library_memberships"],
            before.Except(await SnapshotAsync()).Select(line => line.Split(' ', 2)[0]).Order(StringComparer.Ordinal));
    }

    private async Task BrokenRequestsAreRefusedAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Broken");
        Held book = await AddBookAsync(libraryId, "Whole");
        object One(long copy = 1, long details = 1, long cover = 0, object?[]? notes = null, Guid? copyId = null) => new
        {
            copyId = copyId ?? book.CopyId,
            copyRevision = copy,
            detailsRevision = details,
            coverRevision = cover,
            notes,
        };
        object[][] broken =
        [
            [One(), One()],
            [One(copy: 0)],
            [One(details: 0)],
            [One(cover: -1)],
            [One(copyId: Guid.Empty)],
            [One(notes: [null])],
            [One(notes: [new { id = Guid.NewGuid(), revision = 0 }])],
            [One(notes: [new { id = Guid.Empty, revision = 1 }])],
            [null!],
        ];
        foreach (object[] books in broken)
        {
            await RefuseBothAsync(libraryId, new { books }, new { copied = new { books }, confirmationToken = "" },
                HttpStatusCode.BadRequest, "intake.take_back_invalid");
        }
        // No token, or one of another set, removes nothing.
        foreach (string? token in new[] { "", null, new string('0', 64) })
        {
            await RefuseAsync(HttpMethod.Post, TakeBack(libraryId),
                new { copied = new { books = new[] { One() } }, confirmationToken = token },
                HttpStatusCode.Conflict, "intake.take_back_changed");
        }
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private async Task AChangeAfterThePreviewStopsEverythingAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Meanwhile");
        await ReadAsync(await AddBookAsync(libraryId, "One"));
        Held second = await AddBookAsync(libraryId, "Two");
        await ReadAsync(second);
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        JsonElement old = await PreviewAsync(libraryId, known);
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{second.WorkId:D}", new { stars = 1, expectedRevision = 1 });
        string[] before = await SnapshotAsync();
        await RefuseAsync(HttpMethod.Post, TakeBack(libraryId), Confirm(known, old),
            HttpStatusCode.Conflict, "intake.take_back_changed");
        Assert.Equal(before, await SnapshotAsync());

        // Also when the same books would go, but the library no longer would.
        Guid joined = await CopyLibraryAsync("Joined");
        await AddBookAsync(joined, "Three");
        Dictionary<string, object?> all = await RememberAsync(joined);
        JsonElement whole = await PreviewAsync(joined, all);
        await JoinAsync(joined, "Viewer");
        await RefuseAsync(HttpMethod.Post, TakeBack(joined), Confirm(all, whole),
            HttpStatusCode.Conflict, "intake.take_back_changed");
    }

    private async Task AChangeInThatVeryMomentStopsEverythingAsync(string sql, string waiting)
    {
        Guid libraryId = await CopyLibraryAsync("Very moment");
        Held book = await AddBookAsync(libraryId, "Of this moment");
        Read read = await ReadAsync(book);
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        JsonElement preview = await PreviewAsync(libraryId, known);
        string[] before = await SnapshotAsync();

        // The change is under way: taking back has looked at the record as it was
        // and waits before it can remove it.
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlTransaction change = await connection.BeginTransactionAsync(Cancellation);
        await using (var command = new NpgsqlCommand(sql, connection, change))
        {
            command.Parameters.AddWithValue("copy", book.CopyId);
            command.Parameters.AddWithValue("attempt", read.AttemptId);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
        }
        Task refused = RefuseAsync(HttpMethod.Post, TakeBack(libraryId), Confirm(known, preview),
            HttpStatusCode.Conflict, "intake.take_back_changed");
        while ((await LinesAsync(
            $"SELECT 'waits' FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE '{waiting}'")).Length == 0)
        {
            Assert.False(refused.IsCompleted);
            await Task.Delay(20, Cancellation);
        }
        await change.CommitAsync(Cancellation);
        await refused;
        string[] after = await SnapshotAsync();
        Assert.Single(after.Except(before));
        Assert.Equal(before.Length, after.Length);
    }

    private async Task TwoRequestsAtOnceAsync()
    {
        Guid libraryId = await CopyLibraryAsync("At once");
        await ReadAsync(await AddBookAsync(libraryId, "Once"));
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        JsonElement preview = await PreviewAsync(libraryId, known);
        HttpStatusCode[] answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using HttpResponseMessage response = await RequestAsync(
                HttpMethod.Post, TakeBack(libraryId), Confirm(known, preview));
            return response.StatusCode;
        }));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound],
            answers.Order());
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.libraries WHERE id = @id", libraryId));
    }

    private async Task WhileABackupRunsNothingIsRemovedAsync()
    {
        Guid libraryId = await CopyLibraryAsync("Backed up");
        await AddBookAsync(libraryId, "In the backup");
        Dictionary<string, object?> known = await RememberAsync(libraryId);
        JsonElement preview = await PreviewAsync(libraryId, known);
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_lock(1280724273, 1)", connection))
        {
            await command.ExecuteNonQueryAsync(Cancellation);
        }
        await RefuseAsync(HttpMethod.Post, TakeBack(libraryId), Confirm(known, preview),
            HttpStatusCode.ServiceUnavailable, "intake.take_back_busy");
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_unlock(1280724273, 1)", connection))
        {
            await command.ExecuteNonQueryAsync(Cancellation);
        }
        await TakeBackAsync(libraryId, known, preview);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.libraries WHERE id = @id", libraryId));
    }

    private async Task RefuseBothAsync(
        Guid libraryId,
        object copied,
        object confirmation,
        HttpStatusCode status,
        string code,
        Person? who = null)
    {
        await RefuseAsync(HttpMethod.Post, TakeBack(libraryId) + "/preview", copied, status, code, who);
        await RefuseAsync(HttpMethod.Post, TakeBack(libraryId), confirmation, status, code, who);
    }
}
