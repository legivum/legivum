using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.Modules.Intake.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class IsbnIntakeLookupIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Lookup_RequiresAuthenticationValidatesIsbnAndReturnsEditableDraft()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        factory.IntakeProviderOverride = new StubProvider(
            IsbnMetadataProviderResult.Found(new IsbnMetadataProviderCandidate(
                "9780140449143",
                "The Republic",
                "A dialogue",
                ["Plato"],
                "Penguin",
                2003,
                416,
                "eng",
                "https://openlibrary.org/isbn/9780140449143",
                "OpenLibrary",
                [])));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

        using HttpResponseMessage anonymous = await client.GetAsync(
            "/api/v1/intake/isbn/9780140449143",
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        string cookie = await CompleteSetupAsync(client, factory, timeout.Token);
        using HttpResponseMessage invalid = await GetAsync(
            client,
            "/api/v1/intake/isbn/9780140449142",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            invalid,
            HttpStatusCode.BadRequest,
            "legivum.intake.isbn_invalid",
            timeout.Token);

        using HttpResponseMessage found = await GetAsync(
            client,
            "/api/v1/intake/isbn/978-0-14-044914-3",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.True(found.Headers.CacheControl?.NoStore);
        using JsonDocument body = JsonDocument.Parse(
            await found.Content.ReadAsStringAsync(timeout.Token));
        Assert.Equal("Found", body.RootElement.GetProperty("status").GetString());
        JsonElement candidate = body.RootElement.GetProperty("candidate");
        Assert.Equal("9780140449143", candidate.GetProperty("isbn").GetString());
        Assert.Equal("The Republic", candidate.GetProperty("title").GetString());
        Assert.Equal("Penguin", candidate.GetProperty("publisher").GetString());
        Assert.Equal("OpenLibrary", candidate.GetProperty("provider").GetString());
        Assert.False(candidate.TryGetProperty("rawProviderResponse", out _));
        Assert.Contains(
            candidate.GetProperty("sources").EnumerateArray(),
            source => source.GetProperty("field").GetString() == "title" &&
                source.GetProperty("sourceUrl").GetString() ==
                    "https://openlibrary.org/isbn/9780140449143");

        using HttpResponseMessage anonymousSearch = await client.GetAsync(
            "/api/v1/intake/books?text=republic",
            timeout.Token);
        await AssertProblemAsync(
            anonymousSearch,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        foreach (string text in new[] { "", "%20", new string('x', 401) })
        {
            using HttpResponseMessage invalidSearch = await GetAsync(
                client,
                $"/api/v1/intake/books?text={text}",
                cookie,
                timeout.Token);
            await AssertProblemAsync(
                invalidSearch,
                HttpStatusCode.BadRequest,
                "legivum.intake.text_invalid",
                timeout.Token);
        }
    }

    private static async Task<string> CompleteSetupAsync(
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
                username = "IntakeTester",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
    }

    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string target,
        string cookie,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        Assert.Equal(status, response.StatusCode);
        using JsonDocument body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private sealed class StubProvider(IsbnMetadataProviderResult result)
        : IIsbnMetadataProvider
    {
        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken) => Task.FromResult(result);
    }
}
