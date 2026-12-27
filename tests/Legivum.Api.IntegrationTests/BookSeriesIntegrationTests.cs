using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class BookSeriesIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task SeriesAndHeight_AreKeptEditableAndSortTheList()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Session session = await SignInAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(session, timeout.Token);
        string books = $"/api/v1/libraries/{libraryId:D}/books";

        Guid entryId = Guid.Empty;
        foreach ((string title, string? series, string? number, int? height) in new[]
        {
            ("Onuncu", (string?)"Şiir Dizisi", (string?)"10", (int?)195),
            ("Dizisiz", null, null, null),
            ("Numarasız", "Şiir Dizisi", null, 210),
            ("İkinci", " şiir dizisi ", "2", 195),
            ("Klasik", "Çağdaş Klasikler", "101", null),
        })
        {
            using HttpResponseMessage added = await session.SendAsync(
                HttpMethod.Post,
                books,
                new
                {
                    title,
                    format = "Print",
                    copyMedium = "Physical",
                    seriesTitle = series,
                    seriesNumber = number,
                    heightMillimetres = height,
                },
                timeout.Token);
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            using JsonDocument body = await ReadJsonAsync(added, timeout.Token);
            if (title == "Onuncu")
            {
                entryId = body.RootElement.GetProperty("catalogEntryId").GetGuid();
            }
        }

        // A series stands together by number; books without one come last.
        var order = new List<string?>();
        string? cursor = null;
        do
        {
            using JsonDocument page = await session.ReadAsync(
                $"{books}?sort=Series&limit=2" +
                (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}"),
                timeout.Token);
            order.AddRange(page.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => $"{item.GetProperty("title").GetString()} {item.GetProperty("heightMillimetres")}"));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && order.Count < 10);
        Assert.Equal(["Klasik ", "İkinci 195", "Onuncu 195", "Numarasız 210", "Dizisiz "], order);

        string entry = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}";
        using (JsonDocument metadata = await session.ReadAsync(entry, timeout.Token))
        {
            Assert.Equal("Şiir Dizisi", metadata.RootElement.GetProperty("seriesTitle").GetString());
            Assert.Equal("10", metadata.RootElement.GetProperty("seriesNumber").GetString());
            Assert.Equal(195, metadata.RootElement.GetProperty("heightMillimetres").GetInt32());
        }
        foreach (object invalid in new object[]
        {
            new { expectedRevision = 1, title = "Onuncu", seriesNumber = "10" },
            new { expectedRevision = 1, title = "Onuncu", heightMillimetres = 19 },
            new { expectedRevision = 1, title = "Onuncu", heightMillimetres = 2001 },
            new { expectedRevision = 1, title = "Onuncu", seriesTitle = new string('x', 301) },
            new { expectedRevision = 1, title = "Onuncu", seriesTitle = "x", seriesNumber = new string('1', 41) },
        })
        {
            using HttpResponseMessage refused = await session.SendAsync(
                HttpMethod.Put, entry, invalid, timeout.Token);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        using HttpResponseMessage cleared = await session.SendAsync(
            HttpMethod.Put,
            entry,
            new { expectedRevision = 1, title = "Onuncu", heightMillimetres = 200 },
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using JsonDocument after = await ReadJsonAsync(cleared, timeout.Token);
        Assert.Equal(JsonValueKind.Null, after.RootElement.GetProperty("seriesTitle").ValueKind);
        Assert.Equal(JsonValueKind.Null, after.RootElement.GetProperty("seriesNumber").ValueKind);
        Assert.Equal(200, after.RootElement.GetProperty("heightMillimetres").GetInt32());
    }

    private sealed record Session(HttpClient Client, Guid AccountId, string Cookie, string Csrf)
    {
        internal async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string path,
            object? content,
            CancellationToken cancellationToken,
            bool csrf = true)
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = content is null ? null : JsonContent.Create(content),
            };
            request.Headers.TryAddWithoutValidation("Cookie", Cookie);
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
            if (csrf)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", Csrf);
            }
            return await Client.SendAsync(request, cancellationToken);
        }

        internal async Task<JsonDocument> ReadAsync(string path, CancellationToken cancellationToken)
        {
            using HttpResponseMessage response = await SendAsync(
                HttpMethod.Get, path, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await ReadJsonAsync(response, cancellationToken);
        }
    }

    private async Task<Session> SignInAsync(HttpClient client, CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Collector", password = "correct horse battery staple 2026" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return new Session(
            client,
            body.RootElement.GetProperty("accountId").GetGuid(),
            cookie,
            body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static async Task<Guid> CreateLibraryAsync(
        Session session,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Post, "/api/v1/libraries", new { name = "Series" }, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        (await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken))!;
}
