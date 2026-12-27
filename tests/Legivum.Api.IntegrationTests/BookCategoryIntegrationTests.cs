using System.Net;
using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class BookCategoryIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Categories_AreOwnNamesOfOneLibrary()
    {
        Guid library = instance.PrivateLibraryId;
        Guid entry = instance.PrivateBook.CatalogEntryId;
        string book = $"/api/v1/libraries/{library:D}/catalog-entries/{entry:D}/categories";
        string categories = $"/api/v1/libraries/{library:D}/categories";
        Assert.Empty(await NamesAsync(book));

        // Case and accents do not make another category; the first spelling stays.
        Assert.Equal(["Felsefe", "Şiir"], await SetAsync(book, "Şiir", " Felsefe ", "felsefe"));
        Assert.Equal(["Felsefe", "Şiir"], await SetAsync(book, "FELSEFE", "siir"));
        Assert.Equal(["Felsefe: 1", "Şiir: 1"], await CountsAsync(categories));

        // Setting replaces; a category without books stays until it is removed.
        Assert.Equal(["Felsefe"], await SetAsync(book, "Felsefe"));
        Assert.Equal(["Felsefe: 1", "Şiir: 0"], await CountsAsync(categories));
        Guid philosophy = await IdAsync(categories, "Felsefe");
        Guid poetry = await IdAsync(categories, "Şiir");

        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "siir" }, HttpStatusCode.Conflict);
        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "FELSEFE" }, HttpStatusCode.NoContent);
        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "Düşünce" }, HttpStatusCode.NoContent);
        Assert.Equal(["Düşünce"], await NamesAsync(book));

        // The own name may stand for a subject that every Legivum knows.
        Assert.Null(await SubjectAsync(categories, "Düşünce"));
        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "Düşünce", subject = "philosophy" }, HttpStatusCode.NoContent);
        Assert.Equal("philosophy", await SubjectAsync(categories, "Düşünce"));
        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "Düşünce", subject = "Philosophy" }, HttpStatusCode.BadRequest);
        await SendAsync(HttpMethod.Put, $"{categories}/{philosophy:D}", new { name = "Düşünce" }, HttpStatusCode.NoContent);
        Assert.Null(await SubjectAsync(categories, "Düşünce"));

        foreach (object invalid in new object[]
        {
            new { names = Of(" ") },
            new { names = Of("two\nlines") },
            new { names = Of(new string('a', 81)) },
            new { names = Enumerable.Range(0, 11).Select(number => $"Ad {number}").ToArray() },
        })
        {
            await SendAsync(HttpMethod.Put, book, invalid, HttpStatusCode.BadRequest);
        }
        Assert.Equal(["Düşünce"], await NamesAsync(book));

        // The guest is no member here; the book of another library is unknown.
        await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.NotFound, instance.Guest);
        await SendAsync(HttpMethod.Put, book, new { names = Of("Benim") }, HttpStatusCode.NotFound, instance.Guest);
        await SendAsync(
            HttpMethod.Put,
            $"/api/v1/libraries/{instance.SharedLibraryId:D}/catalog-entries/{entry:D}/categories",
            new { names = Of("Yanlış") },
            HttpStatusCode.NotFound);

        await SendAsync(HttpMethod.Delete, $"{categories}/{philosophy:D}", null, HttpStatusCode.NoContent);
        await SendAsync(HttpMethod.Delete, $"{categories}/{philosophy:D}", null, HttpStatusCode.NoContent);
        Assert.Empty(await NamesAsync(book));
        Assert.Equal(["Şiir: 0"], await CountsAsync(categories));
        await SendAsync(HttpMethod.Delete, $"{categories}/{poetry:D}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Categories_FilterTheBooksInEveryOrder_AndChangeForSeveral()
    {
        Guid library = instance.SharedLibraryId;
        string books = $"/api/v1/libraries/{library:D}/books";
        string categories = $"/api/v1/libraries/{library:D}/categories";
        Guid[] entries =
        [
            instance.SharedBook.CatalogEntryId,
            await AddBookAsync(library, "Birinci"),
            await AddBookAsync(library, "İkinci"),
        ];

        // Every member sees them; only those who may edit books change them.
        await SendAsync(HttpMethod.Post, $"{categories}/change-books",
            new { catalogEntryIds = entries[1..], add = Of("Tarih"), remove = Array.Empty<Guid>() },
            HttpStatusCode.Forbidden, instance.Guest);
        await SendAsync(HttpMethod.Post, $"{categories}/change-books",
            new { catalogEntryIds = entries[1..], add = Of("Tarih"), remove = Array.Empty<Guid>() },
            HttpStatusCode.NoContent);
        Assert.Equal(["Tarih: 2"], await CountsAsync(categories, instance.Guest));
        Guid history = await IdAsync(categories, "Tarih");

        foreach (string sort in Of("Newest", "Title", "Author", "Publisher", "Year", "Series"))
        {
            var found = new List<Guid>();
            string? cursor = null;
            do
            {
                using JsonDocument page = await SendAsync(
                    HttpMethod.Get,
                    $"{books}?limit=1&sort={sort}&category={history:D}" +
                        (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"),
                    null,
                    HttpStatusCode.OK);
                found.Add(Assert.Single(page.RootElement.GetProperty("items").EnumerateArray())
                    .GetProperty("catalogEntryId").GetGuid());
                cursor = page.RootElement.GetProperty("nextCursor").GetString();
            }
            while (cursor is not null && found.Count < 5);
            Assert.Equal(entries[1..].Order(), found.Order());
        }

        // A category of no library here finds nothing and says nothing.
        using (JsonDocument none = await SendAsync(HttpMethod.Get, $"{books}?category={Guid.NewGuid():D}", null, HttpStatusCode.OK))
        {
            Assert.Empty(none.RootElement.GetProperty("items").EnumerateArray());
        }

        // One category given and one taken away in one step; one unknown book
        // changes nothing at all.
        await SendAsync(HttpMethod.Post, $"{categories}/change-books",
            new { catalogEntryIds = (Guid[])[entries[0], Guid.NewGuid()], add = Of("Roman"), remove = Array.Empty<Guid>() },
            HttpStatusCode.NotFound);
        Assert.Equal(["Tarih: 2"], await CountsAsync(categories));
        await SendAsync(HttpMethod.Post, $"{categories}/change-books",
            new { catalogEntryIds = entries, add = Of("Roman"), remove = (Guid[])[history] },
            HttpStatusCode.NoContent);
        Assert.Equal(["Roman: 3", "Tarih: 0"], await CountsAsync(categories));
    }

    private static string[] Of(params string[] names) => names;

    private async Task<Guid> AddBookAsync(Guid library, string title)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument created = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/libraries/{library:D}/books",
                new { title, authors = Of("Yazar"), format = "Print", copyMedium = "Physical" }),
            HttpStatusCode.Created,
            Cancellation);
        return created.RootElement.GetProperty("catalogEntryId").GetGuid();
    }

    private async Task<string[]> SetAsync(string book, params string[] names)
    {
        using JsonDocument saved = await SendAsync(HttpMethod.Put, book, new { names }, HttpStatusCode.OK);
        return Names(saved);
    }

    private async Task<string[]> NamesAsync(string book)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, book, null, HttpStatusCode.OK);
        return Names(found);
    }

    private static string[] Names(JsonDocument body) =>
        [.. body.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString()!)];

    private async Task<string[]> CountsAsync(string categories, TestAccount? account = null)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.OK, account);
        return [.. found.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => $"{item.GetProperty("name").GetString()}: {item.GetProperty("bookCount").GetInt32()}")];
    }

    private async Task<string?> SubjectAsync(string categories, string name)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.OK);
        return found.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == name)
            .GetProperty("subject").GetString();
    }

    private async Task<Guid> IdAsync(string categories, string name)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.OK);
        return found.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == name)
            .GetProperty("id").GetGuid();
    }

    private async Task<JsonDocument> SendAsync(
        HttpMethod method,
        string path,
        object? body,
        HttpStatusCode expected,
        TestAccount? account = null)
    {
        using HttpClient http = instance.CreateClient();
        return await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(account ?? instance.Owner, method, path, body),
            expected,
            Cancellation);
    }
}
