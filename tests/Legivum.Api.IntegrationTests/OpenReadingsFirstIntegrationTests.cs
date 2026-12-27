using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class OpenReadingsFirstIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    // The home page shows what is being read from the first page of this list. A
    // reader who recorded twenty finished books saw nothing in progress there.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task List_PutsOpenReadingsBeforeNewerFinishedOnes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Session session = await SignInAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(session, timeout.Token);
        foreach ((string title, string status) in new[]
        {
            ("Okunan 1", "Reading"), ("Biten 1", "Completed"), ("Okunan 2", "Reading"),
            ("Biten 2", "Completed"), ("Biten 3", "Completed"), ("Biten 4", "Completed"),
        })
        {
            Guid entryId = await CreateAsync(
                session,
                $"/api/v1/libraries/{libraryId:D}/books",
                new { title, format = "Print", copyMedium = "Physical" },
                "catalogEntryId",
                timeout.Token);
            await CreateAsync(
                session,
                "/api/v1/readings",
                new { targetKind = "LibraryCatalogEntry", targetId = entryId, status },
                "id",
                timeout.Token);
        }

        string[] expected = ["Okunan 2", "Okunan 1", "Biten 4", "Biten 3", "Biten 2", "Biten 1"];
        // Pages end among the open ones, between the two kinds and among the rest.
        foreach (int limit in new[] { 1, 2, 4, 20 })
        {
            var titles = new List<string?>();
            string? cursor = null;
            do
            {
                using JsonDocument page = await session.ReadAsync(
                    $"/api/v1/readings?limit={limit}" +
                    (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}"),
                    timeout.Token);
                titles.AddRange(page.RootElement.GetProperty("items").EnumerateArray()
                    .Select(item => item.GetProperty("title").GetString()));
                cursor = page.RootElement.GetProperty("nextCursor").GetString();
            }
            while (cursor is not null && titles.Count < 20);
            Assert.Equal(expected, titles);
        }

        foreach (string cursor in new[] { "x", "open.", "open.x" })
        {
            using HttpResponseMessage refused = await session.SendAsync(
                HttpMethod.Get, $"/api/v1/readings?cursor={cursor}", null, timeout.Token);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
    }

    private static async Task<Guid> CreateAsync(
        Session session,
        string path,
        object content,
        string id,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Post, path, content, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty(id).GetGuid();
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
            new { credential, username = "OpenFirst", password = "correct horse battery staple 2026" },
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
            HttpMethod.Post, "/api/v1/libraries", new { name = "Exported" }, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        (await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken))!;
}
