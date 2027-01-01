using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// A library copied from a phone, and what its tests need to look at it.
public abstract class LibraryTakeBackTestBase(IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>, IAsyncLifetime
{
    private HttpClient client = null!;
    private protected Person Owner { get; private set; } = null!;
    private protected Person Other { get; private set; } = null!;

    private protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private protected string ConnectionString => factory.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Owner = await CompleteSetupAsync();
        Other = await CreateOtherAsync();
    }

    public ValueTask DisposeAsync()
    {
        client.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private protected static string[] Names(params string[] names) => names;

    private protected static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private protected static string LibraryPath(Guid libraryId) => $"/api/v1/libraries/{libraryId:D}";

    private protected static string TakeBack(Guid libraryId) => LibraryPath(libraryId) + "/take-back";

    private protected static string BookPath(Guid libraryId, Held book) =>
        $"{LibraryPath(libraryId)}/catalog-entries/{book.EntryId:D}";

    private protected static string CopyPath(Guid libraryId, Held book) =>
        $"{LibraryPath(libraryId)}/copies/{book.CopyId:D}";

    private protected async Task<Guid> CreateLibraryAsync(string name, Guid? phoneCopyId, Guid? key = null) =>
        Id(await SendOkAsync(HttpMethod.Post, "/api/v1/libraries", new { name, phoneCopyId }, key: key));

    private protected Task<Guid> CopyLibraryAsync(string name) => CreateLibraryAsync(name, Guid.NewGuid());

    private protected async Task<Guid> AddPlaceAsync(Guid libraryId, string name, Guid? parent = null, Person? who = null) =>
        Id(await SendOkAsync(HttpMethod.Post, LibraryPath(libraryId) + "/locations",
            new { name, parentLocationId = parent }, who));

    private protected async Task<Held> AddBookAsync(
        Guid libraryId,
        string title,
        Guid? locationId = null,
        DateTimeOffset? addedAt = null,
        Person? who = null)
    {
        JsonElement book = await SendOkAsync(HttpMethod.Post, LibraryPath(libraryId) + "/books", new
        {
            title,
            authors = Names($"Author of {title}"),
            format = "Print",
            copyMedium = "Physical",
            locationId,
            addedAt,
        }, who);
        Guid copyId = Id(book);
        return new Held(
            copyId,
            book.GetProperty("catalogEntryId").GetGuid(),
            Guid.Parse((await LinesAsync(
                """
                SELECT edition.work_id::text FROM libraries.copies copy
                JOIN catalog.library_editions binding ON binding.id = copy.catalog_entry_id
                JOIN catalog.editions edition ON edition.id = binding.edition_id
                WHERE copy.id = @id
                """,
                copyId))[0]));
    }

    // A finished reading, stars and a note; the IDs are the phone's.
    private protected async Task<Read> ReadAsync(Held book, int stars = 3)
    {
        var read = new Read(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await SendOkAsync(HttpMethod.Post, "/api/v1/readings", new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = book.EntryId,
            status = "Completed",
            finishedYear = 2019,
            readingId = read.ReadingId,
            attemptId = read.AttemptId,
        });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/work-ratings/{book.WorkId:D}", new { stars });
        await SendOkAsync(HttpMethod.Put, $"/api/v1/reading-notes/{read.NoteId:D}",
            new { workId = book.WorkId, text = "A note" });
        return read;
    }

    private protected async Task<Guid> ListAsync(Held book, Person? who = null) =>
        Id((await SendOkAsync(HttpMethod.Post, "/api/v1/to-read/entries",
            new { targetKind = "LibraryCatalogEntry", targetId = book.EntryId }, who)).GetProperty("entry"));

    private protected async Task UploadAsync(Guid libraryId, Held book, int revision, bool spine = false)
    {
        using var bitmap = new SKBitmap(spine ? 30 : 120, 200);
        bitmap.Erase(SKColors.Green);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var content = new ByteArrayContent(data.ToArray());
        content.Headers.ContentType = new("image/png");
        using HttpResponseMessage response = await RequestAsync(
            HttpMethod.Put,
            $"{BookPath(libraryId, book)}/cover{(spine ? "/spine" : "")}?expectedRevision={revision}",
            content);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Cancellation));
    }

    // What a phone remembers when its copying stops here: each record of the
    // owner with the revision it has now.
    private protected async Task<Dictionary<string, object?>> RememberAsync(Guid libraryId)
    {
        string[] books = await LinesAsync(
            """
            SELECT jsonb_build_object(
                'copyId', copy.id,
                'copyRevision', copy.revision,
                'detailsRevision', binding.revision,
                'coverRevision', COALESCE((SELECT cover.revision FROM media.book_covers cover
                    WHERE cover.catalog_entry_id = binding.id), 0),
                'ratingRevision', (SELECT rating.revision FROM reading.ratings rating
                    WHERE rating.work_id = edition.work_id AND rating.account_id = library.created_by_account_id),
                'toReadEntry', (SELECT jsonb_build_object('id', entry.id, 'revision', entry.revision)
                    FROM planning.list_entries entry JOIN planning.lists list ON list.id = entry.list_id
                    WHERE entry.work_id = edition.work_id AND list.account_id = library.created_by_account_id
                      AND entry.taken_off_at IS NULL),
                'attempts', (SELECT jsonb_agg(jsonb_build_object('id', attempt.id, 'revision', attempt.revision))
                    FROM reading.attempts attempt JOIN reading.readings reading ON reading.id = attempt.reading_id
                    WHERE reading.work_id = edition.work_id AND reading.account_id = library.created_by_account_id),
                'sessions', (SELECT jsonb_agg(jsonb_build_object('id', session.id, 'revision', session.revision))
                    FROM reading.sessions session JOIN reading.readings reading ON reading.id = session.reading_id
                    WHERE reading.work_id = edition.work_id AND reading.account_id = library.created_by_account_id),
                'notes', (SELECT jsonb_agg(jsonb_build_object('id', note.id, 'revision', note.revision))
                    FROM reading.notes note
                    WHERE note.work_id = edition.work_id AND note.account_id = library.created_by_account_id))::text
            FROM libraries.copies copy
            JOIN libraries.libraries library ON library.id = copy.library_id
            JOIN catalog.library_editions binding ON binding.id = copy.catalog_entry_id
            JOIN catalog.editions edition ON edition.id = binding.edition_id
            WHERE copy.library_id = @id
            """,
            libraryId);
        return new()
        {
            ["books"] = books.Select(book => JsonDocument.Parse(book).RootElement.Clone()).ToArray(),
            ["locationIds"] = await LinesAsync("SELECT id::text FROM libraries.locations WHERE library_id = @id", libraryId),
        };
    }

    private protected Task<JsonElement> PreviewAsync(Guid libraryId, object copied) =>
        SendOkAsync(HttpMethod.Post, TakeBack(libraryId) + "/preview", copied);

    private protected static object Confirm(object copied, JsonElement preview) =>
        new { copied, confirmationToken = preview.GetProperty("confirmationToken").GetString() };

    private protected Task<JsonElement> TakeBackAsync(Guid libraryId, object copied, JsonElement preview) =>
        SendOkAsync(HttpMethod.Post, TakeBack(libraryId), Confirm(copied, preview));

    private protected static JsonElement Outcome(JsonElement preview) => preview.GetProperty("outcome");

    private protected static string Counts(JsonElement outcome) => string.Join(", ", outcome.GetProperty("removes")
        .EnumerateObject().Select(count => $"{count.Name} {count.Value.GetInt32()}"));

    private protected static string? StaysBecause(JsonElement outcome)
    {
        string? reason = outcome.GetProperty("libraryStaysBecause").GetString();
        Assert.Equal(reason is null, outcome.GetProperty("removesLibrary").GetBoolean());
        return reason;
    }

    private protected async Task<JsonElement> SendOkAsync(
        HttpMethod method,
        string path,
        object? body,
        Person? who = null,
        Guid? key = null)
    {
        using HttpResponseMessage response = await RequestAsync(method, path, body, who, key);
        string text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private protected async Task RefuseAsync(
        HttpMethod method,
        string path,
        object? body,
        HttpStatusCode status,
        string code,
        Person? who = null)
    {
        using HttpResponseMessage response = await RequestAsync(method, path, body, who);
        string text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(status == response.StatusCode, $"{method} {path}: {response.StatusCode} {text}");
        Assert.Equal($"legivum.{code}", JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }

    private protected async Task<HttpResponseMessage> RequestAsync(
        HttpMethod method,
        string path,
        object? body,
        Person? who = null,
        Guid? key = null)
    {
        who ??= Owner;
        using var request = new HttpRequestMessage(method, path)
        {
            Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)),
        };
        request.Headers.TryAddWithoutValidation("Cookie", who.Cookie);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", (key ?? Guid.NewGuid()).ToString("D"));
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", who.Csrf);
        return await client.SendAsync(request, Cancellation);
    }

    // Every row of every table that holds books and readings. Left out is what
    // moves on purpose: how often a list changed, the signal for other devices,
    // and the photo files that the cleanup removes later.
    private protected async Task<string[]> SnapshotAsync()
    {
        string[] tables = await LinesAsync(
            """
            SELECT schemaname || '.' || tablename FROM pg_tables
            WHERE schemaname IN ('catalog', 'libraries', 'reading', 'planning', 'media', 'intake')
              AND tablename NOT IN ('library_change_journal', 'account_library_sync_states')
            ORDER BY 1
            """);
        var lines = new List<string>();
        foreach (string table in tables)
        {
            string row = table == "planning.lists"
                ? "(to_jsonb(r) - 'revision' - 'updated_at')::text"
                : "to_jsonb(r)::text";
            string which = table == "media.cover_objects" ? "WHERE state = 'Ready'" : "";
            lines.AddRange(await LinesAsync($"SELECT '{table} ' || {row} FROM {table} r {which} ORDER BY 1"));
        }
        return [.. lines];
    }

    private protected async Task<int> CountAsync(string sql, Guid id) =>
        int.Parse((await LinesAsync($"SELECT ({sql})::text", id))[0], CultureInfo.InvariantCulture);

    private protected async Task<string[]> LinesAsync(string sql, Guid? id = null)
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

    private protected async Task ExecuteAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("other", Other.Id);
        Assert.NotEqual(0, await command.ExecuteNonQueryAsync(Cancellation));
    }

    private protected Task JoinAsync(Guid libraryId, string role) => ExecuteAsync(
        $"INSERT INTO libraries.library_memberships (library_id, account_id, role, joined_at) VALUES (@id, @other, '{role}', NOW())",
        libraryId);

    private async Task<Person> CompleteSetupAsync()
    {
        string credential = await factory.IssueSetupCredentialAsync(Cancellation);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Mover", password = "correct horse battery staple 2026" },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        return new Person(
            body.GetProperty("accountId").GetGuid(),
            string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])),
            body.GetProperty("csrfToken").GetString()!);
    }

    private async Task<Person> CreateOtherAsync()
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
                VALUES (@account, 'Other', 'OTHER', 'Active', FALSE, @stamp, NOW(), NOW());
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

    private protected sealed record Person(Guid Id, string Cookie, string Csrf);

    private protected sealed record Held(Guid CopyId, Guid EntryId, Guid WorkId);

    private protected sealed record Read(Guid ReadingId, Guid AttemptId, Guid NoteId);
}
