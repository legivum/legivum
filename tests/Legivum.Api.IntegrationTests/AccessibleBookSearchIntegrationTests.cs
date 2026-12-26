using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class AccessibleBookSearchIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Search_IsAccessibleBoundedFilterableAndMatchesCatalogMetadata()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(client, factory, timeout.Token);
        Guid home = await CreateLibraryAsync(client, cookie, csrf, "Home", timeout.Token);
        Guid office = await CreateLibraryAsync(client, cookie, csrf, "Office", timeout.Token);
        Guid hidden = await CreateLibraryAsync(client, cookie, csrf, "Hidden", timeout.Token);
        Guid shelf = await CreateLocationAsync(client, home, cookie, csrf, "Top shelf", timeout.Token);

        Guid republic = await AddBookAsync(
            client,
            home,
            cookie,
            csrf,
            "The Republic",
            "Politeia",
            "9780306406157",
            ["Plato"],
            ["Robin Waterfield"],
            timeout.Token,
            "Penguin Books");
        Guid republicOffice = await AddBookAsync(
            client,
            office,
            cookie,
            csrf,
            "Republic Companion",
            null,
            null,
            ["A. Scholar"],
            [],
            timeout.Token);
        Guid archived = await AddBookAsync(
            client,
            home,
            cookie,
            csrf,
            "Archived Republic",
            null,
            null,
            ["Archive Only"],
            [],
            timeout.Token);
        Guid secret = await AddBookAsync(
            client,
            hidden,
            cookie,
            csrf,
            "Republic Secret",
            null,
            null,
            ["Hidden Author"],
            [],
            timeout.Token);
        Guid inceMemed = await AddBookAsync(
            client,
            home,
            cookie,
            csrf,
            "İnce Memed",
            null,
            null,
            ["Yaşar Kemal"],
            [],
            timeout.Token,
            "İş Bankası Kültür Yayınları");
        Guid kirmizi = await AddBookAsync(
            client,
            home,
            cookie,
            csrf,
            "Kırmızı Saçlı Kadın",
            null,
            null,
            ["Orhan Pamuk"],
            [],
            timeout.Token);
        await SetCopyDetailsAndHideLibraryAsync(
            factory.ConnectionString,
            republic,
            shelf,
            archived,
            hidden,
            timeout.Token);

        using JsonDocument title = await SearchAsync(client, cookie, "query=repub", timeout.Token);
        Assert.Equal([republicOffice, republic], ReadIds(title));
        Assert.DoesNotContain(secret, ReadIds(title));
        Assert.Equal("Home", title.RootElement.GetProperty("items")[1].GetProperty("libraryName").GetString());
        Assert.Equal("Top shelf", title.RootElement.GetProperty("items")[1].GetProperty("locationName").GetString());
        Assert.Equal("Completed", title.RootElement.GetProperty("items")[1].GetProperty("readingStatus").GetString());
        Assert.True(title.RootElement.GetProperty("items")[1].GetProperty("hasCompleted").GetBoolean());

        // Every word has to match, each in whichever field it likes.
        foreach ((string query, Guid[] expected) in new (string, Guid[])[]
        {
            ("plato republic", [republic]),
            ("REPUBLIC   plato", [republic]),
            ("robin plato", [republic]),
            ("politeia waterfield", [republic]),
            ("kemal memed", [inceMemed]),
            ("Kemal, Yaşar", [inceMemed]),
            ("YASAR ince", [inceMemed]),
            ("saçlı pamuk", [kirmizi]),
            ("the republic", [republic]),
            ("republic pamuk", []),
            ("plato memed", []),
            ("republic hidden", []),
            ("republic 100%", []),
            // A lone mark is not a word, and a wildcard is only a letter.
            ("republic _", [republicOffice, republic]),
            ("plato repu%c", []),
        })
        {
            using JsonDocument words = await SearchAsync(
                client,
                cookie,
                "query=" + Uri.EscapeDataString(query),
                timeout.Token);
            Assert.True(expected.SequenceEqual(ReadIds(words)), query);
            Assert.Equal(expected.Length, words.RootElement.GetProperty("totalCount").GetInt32());
        }

        Assert.Equal([republic], ReadIds(await SearchAsync(client, cookie, "query=polite", timeout.Token)));
        Assert.Equal([republic], ReadIds(await SearchAsync(client, cookie, "query=plato", timeout.Token)));
        Assert.Equal([republic], ReadIds(await SearchAsync(client, cookie, "query=water", timeout.Token)));
        Assert.Equal([republic], ReadIds(await SearchAsync(client, cookie, "query=978-0-306-40615-7", timeout.Token)));
        Assert.Equal(
            [republic],
            ReadIds(await SearchAsync(
                client,
                cookie,
                $"query=repub&libraryId={home:D}",
                timeout.Token)));
        Assert.Equal(
            [republic],
            ReadIds(await SearchAsync(
                client,
                cookie,
                $"query=repub&locationId={shelf:D}",
                timeout.Token)));
        Assert.Equal(
            [archived],
            ReadIds(await SearchAsync(
                client,
                cookie,
                "query=repub&state=Archived",
                timeout.Token)));
        Assert.Equal(
            [republic],
            ReadIds(await SearchAsync(
                client,
                cookie,
                "query=repub&readingStatus=Completed",
                timeout.Token)));
        Assert.Equal(
            [republicOffice],
            ReadIds(await SearchAsync(
                client,
                cookie,
                "query=repub&readingStatus=NotStarted",
                timeout.Token)));

        using JsonDocument firstPage = await SearchAsync(
            client,
            cookie,
            "query=repub&limit=1",
            timeout.Token);
        Assert.Single(ReadIds(firstPage));
        string cursor = Assert.IsType<string>(
            firstPage.RootElement.GetProperty("nextCursor").GetString());
        using JsonDocument secondPage = await SearchAsync(
            client,
            cookie,
            $"query=repub&limit=1&cursor={Uri.EscapeDataString(cursor)}",
            timeout.Token);
        Assert.Single(ReadIds(secondPage));
        Assert.NotEqual(ReadIds(firstPage)[0], ReadIds(secondPage)[0]);

        // Turkish dotted and dotless i match in every case combination.
        foreach (string query in new[] { "İnce", "ince", "INCE", "İNCE MEMED", "yasar kemal" })
        {
            Assert.Equal(
                [inceMemed],
                ReadIds(await SearchAsync(
                    client,
                    cookie,
                    $"query={Uri.EscapeDataString(query)}",
                    timeout.Token)));
        }
        // Accents fold too, so a keyboard without Turkish letters still finds it.
        foreach (string query in new[] { "KIRMIZI", "kırmızı", "Kirmizi", "SAÇLI", "sacli kadin" })
        {
            Assert.Equal(
                [kirmizi],
                ReadIds(await SearchAsync(
                    client,
                    cookie,
                    $"query={Uri.EscapeDataString(query)}",
                    timeout.Token)));
        }
        Assert.Equal(
            ["İş Bankası Kültür Yayınları"],
            await SuggestAsync(
                client,
                cookie,
                $"kind=publishers&query={Uri.EscapeDataString("is bankasi kultur")}",
                timeout.Token));
        Assert.Equal(
            ["Yaşar Kemal"],
            await SuggestAsync(
                client,
                cookie,
                $"kind=authors&query={Uri.EscapeDataString("YAŞAR")}",
                timeout.Token));

        // Without a query, the filters alone browse every accessible copy.
        Assert.Equal(
            [kirmizi, inceMemed, republicOffice, republic],
            ReadIds(await SearchAsync(client, cookie, "limit=50", timeout.Token)));
        Assert.Equal(
            [kirmizi, inceMemed, republicOffice, republic],
            ReadIds(await SearchAsync(client, cookie, "query=%20&limit=50", timeout.Token)));
        Assert.Equal(
            [kirmizi, inceMemed, republicOffice],
            ReadIds(await SearchAsync(
                client,
                cookie,
                "readingStatus=NotStarted,Reading,Paused,Abandoned",
                timeout.Token)));
        Assert.Equal(
            [republic],
            ReadIds(await SearchAsync(client, cookie, "readingStatus=Completed", timeout.Token)));
        Assert.Equal(
            [archived],
            ReadIds(await SearchAsync(client, cookie, "state=Archived", timeout.Token)));
        Assert.Equal(
            [republicOffice],
            ReadIds(await SearchAsync(client, cookie, $"libraryId={office:D}", timeout.Token)));
        // The first page reports how many books match in all.
        using (JsonDocument counted = await SearchAsync(client, cookie, "limit=1", timeout.Token))
        {
            Assert.Equal(4, counted.RootElement.GetProperty("totalCount").GetInt32());
        }

        // Title order walks the folded titles with its own keyset cursor.
        using JsonDocument byTitle = await SearchAsync(client, cookie, "sort=title&limit=2", timeout.Token);
        Assert.Equal([inceMemed, kirmizi], ReadIds(byTitle));
        Assert.Equal(4, byTitle.RootElement.GetProperty("totalCount").GetInt32());
        string titleCursor = Assert.IsType<string>(
            byTitle.RootElement.GetProperty("nextCursor").GetString());
        using (JsonDocument byTitleNext = await SearchAsync(
            client,
            cookie,
            $"sort=title&limit=2&cursor={Uri.EscapeDataString(titleCursor)}",
            timeout.Token))
        {
            Assert.Equal([republicOffice, republic], ReadIds(byTitleNext));
            Assert.Equal(JsonValueKind.Null, byTitleNext.RootElement.GetProperty("totalCount").ValueKind);
            Assert.Equal(JsonValueKind.Null, byTitleNext.RootElement.GetProperty("nextCursor").ValueKind);
        }
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?sort=random", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.filter_invalid",
            timeout.Token);
        // A cursor only resumes the order it came from.
        await AssertProblemAsync(
            await GetAsync(
                client,
                $"/api/v1/search/books?cursor={Uri.EscapeDataString(titleCursor)}",
                cookie,
                timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.cursor_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(
                client,
                $"/api/v1/search/books?sort=title&cursor={Uri.EscapeDataString(titleCursor[..^2] + (titleCursor[^2] == 'A' ? "B" : "A") + titleCursor[^1])}",
                cookie,
                timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.cursor_invalid",
            timeout.Token);

        foreach (string invalidStatus in new[] { "Completed,Completed", "Completed,", ",Reading", "Reading;Paused" })
        {
            await AssertProblemAsync(
                await GetAsync(
                    client,
                    $"/api/v1/search/books?readingStatus={Uri.EscapeDataString(invalidStatus)}",
                    cookie,
                    timeout.Token),
                HttpStatusCode.BadRequest,
                "legivum.search.filter_invalid",
                timeout.Token);
        }

        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=a", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.query_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=repub&state=Lost", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.filter_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=repub&readingStatus=1", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.filter_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=repub&limit=51", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.limit_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=repub&cursor=tampered", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.cursor_invalid",
            timeout.Token);
        Assert.Empty(ReadIds(await SearchAsync(client, cookie, "query=%25%25", timeout.Token)));
        Assert.Empty(ReadIds(await SearchAsync(client, cookie, "query=__", timeout.Token)));

        Assert.Equal(
            ["Plato"],
            await SuggestAsync(client, cookie, "kind=authors&query=Pl", timeout.Token));
        Assert.Equal(
            ["Robin Waterfield"],
            await SuggestAsync(client, cookie, "kind=translators&query=Rob", timeout.Token));
        Assert.Equal(
            ["Penguin Books"],
            await SuggestAsync(client, cookie, "kind=publishers&query=Pen", timeout.Token));
        Assert.Empty(await SuggestAsync(client, cookie, "kind=authors&query=Hidden", timeout.Token));
        Assert.Empty(await SuggestAsync(client, cookie, "kind=authors&query=Archive", timeout.Token));
        Assert.Empty(await SuggestAsync(client, cookie, "kind=authors&query=%25%25", timeout.Token));
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/metadata-suggestions?kind=publishers&query=p", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.metadata_suggestion_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/metadata-suggestions?kind=books&query=Pen", cookie, timeout.Token),
            HttpStatusCode.BadRequest,
            "legivum.search.metadata_suggestion_invalid",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/metadata-suggestions?kind=publishers&query=Pen", string.Empty, timeout.Token),
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        await AssertProblemAsync(
            await GetAsync(client, "/api/v1/search/books?query=repub", string.Empty, timeout.Token),
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
    }

    private static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "SearchOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (cookie, body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using var request = Mutation(HttpMethod.Post, "/api/v1/libraries", cookie, csrf, new { name });
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateLocationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using var request = Mutation(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/locations",
            cookie,
            csrf,
            new { name });
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddBookAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        string title,
        string? originalTitle,
        string? isbn,
        string[] authors,
        string[] translators,
        CancellationToken cancellationToken,
        string? publisher = null)
    {
        using var request = Mutation(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books",
            cookie,
            csrf,
            new
            {
                title,
                originalTitle,
                isbn,
                authors,
                translators,
                publisher,
                format = "Print",
                copyMedium = "Physical",
            });
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static HttpRequestMessage Mutation(
        HttpMethod method,
        string path,
        string cookie,
        string csrf,
        object content)
    {
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(content) };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        return request;
    }

    private static async Task SetCopyDetailsAndHideLibraryAsync(
        string connectionString,
        Guid locatedCopy,
        Guid locationId,
        Guid archivedCopy,
        Guid hiddenLibrary,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE libraries.copies SET location_id = @location WHERE id = @located;
            UPDATE libraries.copies
            SET state = 'Archived', archived_at = NOW(), archived_by_account_id = created_by_account_id,
                revision = revision + 1, updated_at = NOW()
            WHERE id = @archived;
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES (@hidden_account, 'HiddenOwner', 'HIDDENOWNER', 'Active', FALSE,
                    gen_random_uuid(), NOW(), NOW());
            WITH removed AS (
                DELETE FROM libraries.library_memberships
                WHERE library_id = @hidden_library
                RETURNING library_id, role, joined_at
            )
            INSERT INTO libraries.library_memberships (library_id, account_id, role, joined_at)
            SELECT library_id, @hidden_account, role, joined_at FROM removed;
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            SELECT @reading_id, account.id,
                   COALESCE(promotion.local_work_id, edition.work_id),
                   edition.printed_title, NOW(), NOW()
            FROM identity.accounts account
            JOIN libraries.copies copy ON copy.id = @located
            JOIN catalog.library_editions binding ON binding.id = copy.catalog_entry_id
            JOIN catalog.editions edition
              ON edition.id = binding.edition_id AND edition.scope_key = binding.edition_scope_key
            LEFT JOIN catalog.edition_promotions promotion
              ON promotion.shared_edition_id = edition.id
            WHERE account.normalized_username = 'SEARCHOWNER';
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, finished_on, revision,
                 progress_sequence, created_at, updated_at)
            VALUES (@attempt_id, @reading_id, 'Completed', CURRENT_DATE - 1,
                    CURRENT_DATE, 1, 0, NOW(), NOW());
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("location", locationId);
        command.Parameters.AddWithValue("located", locatedCopy);
        command.Parameters.AddWithValue("archived", archivedCopy);
        command.Parameters.AddWithValue("hidden_account", Guid.CreateVersion7());
        command.Parameters.AddWithValue("hidden_library", hiddenLibrary);
        command.Parameters.AddWithValue("reading_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("attempt_id", Guid.CreateVersion7());
        Assert.Equal(6, await command.ExecuteNonQueryAsync(cancellationToken));
        await using var changes = new NpgsqlCommand("""
            SELECT count(*) = 2
                AND count(*) FILTER (WHERE state = 'Removed') = 1
                AND count(*) FILTER (WHERE state = 'Upserted') = 1
            FROM libraries.library_change_journal WHERE library_id = @library;
            """, connection);
        changes.Parameters.AddWithValue("library", hiddenLibrary);
        Assert.Equal(true, await changes.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<JsonDocument> SearchAsync(
        HttpClient client,
        string cookie,
        string query,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await GetAsync(
            client,
            $"/api/v1/search/books?{query}",
            cookie,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await ReadJsonAsync(response, cancellationToken);
    }

    private static async Task<string[]> SuggestAsync(
        HttpClient client,
        string cookie,
        string query,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await GetAsync(
            client,
            $"/api/v1/search/metadata-suggestions?{query}",
            cookie,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return [.. body.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetString()!)];
    }

    private static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string path,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return client.SendAsync(request, cancellationToken);
    }

    private static Guid[] ReadIds(JsonDocument document) =>
        [.. document.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("copyId").GetGuid())];

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
            Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
