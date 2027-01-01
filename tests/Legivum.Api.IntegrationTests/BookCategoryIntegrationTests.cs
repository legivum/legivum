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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Categories_LieUnderEachOther_AndShowTheBooksBelow()
    {
        using JsonDocument made = await SendAsync(
            HttpMethod.Post, "/api/v1/libraries", new { name = "Ağaç" }, HttpStatusCode.Created);
        Guid library = made.RootElement.GetProperty("id").GetGuid();
        string books = $"/api/v1/libraries/{library:D}/books";
        string categories = $"/api/v1/libraries/{library:D}/categories";
        Guid philosophy = await CreateAsync(categories, "Felsefe", null);
        Guid history = await CreateAsync(categories, "Felsefe Tarihi", philosophy);
        Guid antiquity = await CreateAsync(categories, "Antik Çağ", history);
        Guid ethics = await CreateAsync(categories, "Etik", philosophy);

        // One book in two of them counts once above.
        Guid first = await AddBookAsync(library, "Birinci");
        Guid second = await AddBookAsync(library, "İkinci");
        await AddBookAsync(library, "Üçüncü");
        await SetAsync($"/api/v1/libraries/{library:D}/catalog-entries/{first:D}/categories", "Antik Çağ", "Etik");
        await SetAsync($"/api/v1/libraries/{library:D}/catalog-entries/{second:D}/categories", "Felsefe");
        Assert.Equal(
            ["Antik Çağ < Felsefe Tarihi: 1/1", "Etik < Felsefe: 1/1", "Felsefe: 1/2", "Felsefe Tarihi < Felsefe: 0/1"],
            await TreeAsync(categories));
        foreach (string sort in Of("Newest", "Title"))
        {
            Assert.Equal(new[] { first, second }.Order(), await EntriesAsync($"{books}?sort={sort}&category={philosophy:D}"));
            Assert.Equal([first], await EntriesAsync($"{books}?sort={sort}&category={history:D}"));
        }

        // Nothing lies under itself, and there are four levels.
        string CategoryPath(Guid id) => $"{categories}/{id:D}";
        await SendAsync(HttpMethod.Put, CategoryPath(philosophy), new { name = "Felsefe", parent = new { id = (Guid?)antiquity } }, HttpStatusCode.Conflict);
        await SendAsync(HttpMethod.Put, CategoryPath(ethics), new { name = "Etik", parent = new { id = (Guid?)ethics } }, HttpStatusCode.Conflict);
        await SendAsync(HttpMethod.Put, CategoryPath(ethics), new { name = "Etik", parent = new { id = (Guid?)Guid.NewGuid() } }, HttpStatusCode.NotFound);
        Guid stoa = await CreateAsync(categories, "Stoa", antiquity);
        await SendAsync(HttpMethod.Post, categories, new { name = "Seneca", parentId = stoa }, HttpStatusCode.Conflict);
        await SendAsync(HttpMethod.Post, categories, new { name = "stoa" }, HttpStatusCode.Conflict);
        Guid thought = await CreateAsync(categories, "Düşünce", null);
        await SendAsync(HttpMethod.Put, CategoryPath(philosophy), new { name = "Felsefe", parent = new { id = (Guid?)thought } }, HttpStatusCode.Conflict);

        // An app that knows no parents renames without moving.
        await SendAsync(HttpMethod.Put, CategoryPath(ethics), new { name = "Ahlak" }, HttpStatusCode.NoContent);
        Assert.Contains("Ahlak < Felsefe: 1/1", await TreeAsync(categories));
        await SendAsync(HttpMethod.Put, CategoryPath(ethics), new { name = "Ahlak", parent = new { id = (Guid?)null } }, HttpStatusCode.NoContent);
        Assert.Contains("Ahlak: 1/1", await TreeAsync(categories));

        // What lay under a removed category moves one level up.
        await SendAsync(HttpMethod.Delete, CategoryPath(history), null, HttpStatusCode.NoContent);
        await SendAsync(HttpMethod.Delete, CategoryPath(thought), null, HttpStatusCode.NoContent);
        Assert.Equal(
            ["Ahlak: 1/1", "Antik Çağ < Felsefe: 1/1", "Felsefe: 1/2", "Stoa < Antik Çağ: 0/0"],
            await TreeAsync(categories));

        await SendAsync(HttpMethod.Post, categories, new { name = "Gizli" }, HttpStatusCode.NotFound, instance.Guest);
        await SendAsync(HttpMethod.Post, categories, new { name = " " }, HttpStatusCode.BadRequest);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BooksWithoutACategory_AreListedInEveryOrder_AndCounted()
    {
        using JsonDocument made = await SendAsync(
            HttpMethod.Post, "/api/v1/libraries", new { name = "Kategorisiz" }, HttpStatusCode.Created);
        Guid library = made.RootElement.GetProperty("id").GetGuid();
        string books = $"/api/v1/libraries/{library:D}/books";
        string categories = $"/api/v1/libraries/{library:D}/categories";
        Assert.Equal(0, await WithoutAsync(categories));
        Guid sorted = await AddBookAsync(library, "Sıralı");
        Guid[] unsorted =
        [
            await AddBookAsync(library, "Birinci"),
            await AddBookAsync(library, "İkinci"),
            await AddBookAsync(library, "Üçüncü"),
        ];
        Guid archived = await AddBookAsync(library, "Kaldırılan");
        Guid archivedSorted = await AddBookAsync(library, "Kaldırılan Sıralı");
        Guid parent = await CreateAsync(categories, "Üst", null);
        await CreateAsync(categories, "Alt", parent);
        foreach (Guid entry in (Guid[])[sorted, archivedSorted])
        {
            await SetAsync($"/api/v1/libraries/{library:D}/catalog-entries/{entry:D}/categories", "Alt");
        }
        foreach (Guid entry in (Guid[])[archived, archivedSorted])
        {
            await ArchiveAsync(library, entry);
        }

        // Only books with a copy in use count.
        Assert.Equal(3, await WithoutAsync(categories));
        foreach (string sort in Of("Newest", "Title", "Author", "Publisher", "Year", "Series"))
        {
            string path = $"{books}?sort={sort}&withoutCategory=true";
            Assert.Equal(unsorted.Order(), (await WalkAsync(path)).Order());
            Assert.Equal([archived], await WalkAsync($"{path}&state=Archived"));
            await SendAsync(HttpMethod.Get, $"{path}&category={parent:D}", null, HttpStatusCode.BadRequest);
            await SendAsync(HttpMethod.Get, path, null, HttpStatusCode.NotFound, instance.Guest);
        }
        Assert.Equal([sorted], await WalkAsync($"{books}?withoutCategory=false&category={parent:D}"));

        // A book leaves with its first category and comes back without the last.
        string first = $"/api/v1/libraries/{library:D}/catalog-entries/{unsorted[0]:D}/categories";
        await SetAsync(first, "Üst");
        Assert.Equal(2, await WithoutAsync(categories));
        Assert.Equal(unsorted[1..].Order(), (await WalkAsync($"{books}?withoutCategory=true")).Order());
        await SetAsync(first);
        Assert.Equal(3, await WithoutAsync(categories));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BooksWithoutACategory_AreSeenByEveryMember_AndOnlyOfTheLibrary()
    {
        Guid library = instance.SharedLibraryId;
        Guid entry = await AddBookAsync(library, "Herkesin");
        string path = $"/api/v1/libraries/{library:D}/books?withoutCategory=true&sort=Title";
        string categories = $"/api/v1/libraries/{library:D}/categories";

        Guid[] seen = await WalkAsync(path, instance.Guest);
        Assert.Contains(entry, seen);
        Assert.Equal(await WalkAsync(path), seen);
        Assert.Equal(seen.Length, await WithoutAsync(categories, instance.Guest));
    }

    // All pages of a list, one book at a time.
    private async Task<Guid[]> WalkAsync(string path, TestAccount? account = null)
    {
        var found = new List<Guid>();
        string? cursor = null;
        do
        {
            using JsonDocument page = await SendAsync(
                HttpMethod.Get,
                $"{path}&limit=1" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"),
                null,
                HttpStatusCode.OK,
                account);
            found.AddRange(page.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("catalogEntryId").GetGuid()));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && found.Count < 20);
        return [.. found];
    }

    private async Task ArchiveAsync(Guid library, Guid entry)
    {
        using JsonDocument page = await SendAsync(
            HttpMethod.Get, $"/api/v1/libraries/{library:D}/books?limit=50", null, HttpStatusCode.OK);
        JsonElement copy = page.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("catalogEntryId").GetGuid() == entry);
        await SendAsync(
            HttpMethod.Post,
            $"/api/v1/libraries/{library:D}/copies/{copy.GetProperty("id").GetGuid():D}/archive",
            new { expectedRevision = copy.GetProperty("revision").GetInt64() },
            HttpStatusCode.OK);
    }

    private async Task<int> WithoutAsync(string categories, TestAccount? account = null)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.OK, account);
        return found.RootElement.GetProperty("booksWithoutCategory").GetInt32();
    }

    private async Task<Guid> CreateAsync(string categories, string name, Guid? parentId)
    {
        using JsonDocument created = await SendAsync(
            HttpMethod.Post, categories, new { name, parentId }, HttpStatusCode.Created);
        return created.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<Guid[]> EntriesAsync(string path)
    {
        using JsonDocument page = await SendAsync(HttpMethod.Get, path, null, HttpStatusCode.OK);
        return
        [
            .. page.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("catalogEntryId").GetGuid()).Order(),
        ];
    }

    // "name < parent: own books/with those below", by name.
    private async Task<string[]> TreeAsync(string categories)
    {
        using JsonDocument found = await SendAsync(HttpMethod.Get, categories, null, HttpStatusCode.OK);
        JsonElement[] items = [.. found.RootElement.GetProperty("items").EnumerateArray()];
        Dictionary<string, string> names = items.ToDictionary(
            item => item.GetProperty("id").GetString()!,
            item => item.GetProperty("name").GetString()!);
        return
        [
            .. items.Select(item =>
                item.GetProperty("name").GetString() +
                (item.GetProperty("parentId").GetString() is { } parent ? $" < {names[parent]}" : string.Empty) +
                $": {item.GetProperty("bookCount").GetInt32()}/{item.GetProperty("totalBookCount").GetInt32()}"),
        ];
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
