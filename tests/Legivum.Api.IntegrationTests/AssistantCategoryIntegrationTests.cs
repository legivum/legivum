using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// What came with the permissions for categories, the goal and reading notes.
public sealed class AssistantCategoryIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private const string Prepare = "prepare_category_changes";
    private const string Commit = "commit_category_changes";
    private const string Undo = "undo_category_changes";
    private static readonly string[] ReadCategories = ["books:read", "categories:read"];
    private static readonly string[] ChangeCategories = ["books:read", "categories:read", "categories:write"];
    private static readonly string[] BeforeCategories =
        ["books:read", "reading:read", "lists:read", "locations:read", "notes:read", "lists:write"];

    private static readonly Dictionary<string, string[]> Tools = new()
    {
        ["add_book_to_read"] = ["lists:write"],
        ["add_past_reading"] = ["reading:write", "reading:read"],
        ["add_reading_note"] = ["reading-notes:write", "reading-notes:read"],
        ["archive_book"] = ["books:write", "books:read"],
        ["change_reading_note"] = ["reading-notes:write", "reading-notes:read"],
        ["change_reading_status"] = ["reading:write", "reading:read"],
        [Commit] = ChangeCategories,
        ["edit_book"] = ["books:write", "books:read"],
        ["edit_book_to_read"] = ["lists:write"],
        ["get_book"] = ["books:read"],
        ["get_library_overview"] = ["books:read"],
        ["get_reading_goal"] = ["goals:read"],
        ["list_books_to_read"] = ["lists:read"],
        ["list_current_reading"] = ["reading:read"],
        ["list_reading_history"] = ["reading:read"],
        ["list_reading_notes"] = ["reading-notes:read"],
        ["move_book"] = ["locations:write", "locations:read", "books:read"],
        ["move_book_to_read"] = ["lists:write"],
        [Prepare] = ChangeCategories,
        ["put_back_book_to_read"] = ["lists:write"],
        ["rate_book"] = ["reading:write", "reading:read"],
        ["record_reading_progress"] = ["reading:write", "reading:read"],
        ["remove_book_to_read"] = ["lists:write"],
        ["search_books"] = ["books:read"],
        ["set_reading_goal"] = ["goals:write", "goals:read"],
        ["start_reading"] = ["reading:write", "reading:read"],
        ["start_reading_session"] = ["sessions:write", "reading:read"],
        ["stop_reading_session"] = ["sessions:write", "reading:read"],
        [Undo] = ChangeCategories,
    };

    private static readonly string[] Novel = ["Novel"];
    private static readonly string[] Austen = ["Jane Austen"];
    private static readonly string[] Somebody = ["Somebody"];

    private static readonly string[] AllPermissions =
        [.. Tools.Values.SelectMany(needs => needs).Concat(["locations:read", "notes:read"]).Distinct()];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task EveryTool_NeedsAllOfItsPermissionsAndNoOther()
    {
        await using McpClient all = await ConnectAsync(instance.Owner, AllPermissions);
        Assert.Equal(
            Tools.Keys.Order(StringComparer.Ordinal),
            (await all.ListToolsAsync(cancellationToken: Cancellation)).Select(tool => tool.Name));

        foreach (string missing in AllPermissions)
        {
            await using McpClient client = await ConnectAsync(
                instance.Owner, [.. AllPermissions.Where(permission => permission != missing)]);
            string[] hidden = [.. Tools.Where(tool => tool.Value.Contains(missing)).Select(tool => tool.Key)];
            Assert.Equal(
                Tools.Keys.Except(hidden).Order(StringComparer.Ordinal),
                (await client.ListToolsAsync(cancellationToken: Cancellation)).Select(tool => tool.Name));
            foreach (string tool in hidden)
            {
                Assert.Contains(
                    "does not include the permission",
                    await ErrorAsync(client, tool, []),
                    StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task KeyFromBefore_SeesNoMoreThanItDid()
    {
        await using McpClient sorter = await ConnectAsync(instance.Owner, ChangeCategories);
        await GiveAsync(sorter, (instance.PrivateBook.CopyId, ["Yaşar"]));
        await using McpClient old = await ConnectAsync(instance.Owner, BeforeCategories);
        Assert.Equal(11, (await old.ListToolsAsync(cancellationToken: Cancellation)).Count);
        JsonElement found = await CallAsync(old, "search_books", new() { ["query"] = "ince memed" });
        Assert.Equal(JsonValueKind.Null, found.GetProperty("books")[0].GetProperty("categories").ValueKind);
        Assert.Equal(["categories"], Strings(found.GetProperty("notShared")));
        Assert.Equal("NotStarted", found.GetProperty("books")[0].GetProperty("readingStatus").GetString());
        JsonElement book = await CallAsync(old, "get_book", new() { ["bookId"] = instance.PrivateBook.CopyId });
        Assert.Equal(JsonValueKind.Null, book.GetProperty("categories").ValueKind);
        Assert.Equal(["categories"], Strings(book.GetProperty("notShared")));
        JsonElement overview = await CallAsync(old, "get_library_overview", []);
        Assert.All(overview.GetProperty("libraries").EnumerateArray(), library =>
        {
            Assert.Equal(JsonValueKind.Null, library.GetProperty("categories").ValueKind);
            Assert.Equal(JsonValueKind.Null, library.GetProperty("mayEditBooks").ValueKind);
        });
        // A filter must not reveal what the field hides.
        await ErrorAsync(old, "search_books", new() { ["category"] = "Yaşar" });
        await ErrorAsync(old, "search_books", new() { ["withoutCategory"] = true });
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Plan_ChangesNothingUntilItIsCarriedOut_AndCanBeUndone()
    {
        Guid library = await CreateLibraryAsync("Sorted");
        Guid[] books = await AddBooksAsync(library, 60);
        (Guid keyId, McpClient client) = await ConnectWithIdAsync(instance.Owner, ChangeCategories);
        await using McpClient own = client;
        await GiveAsync(client, (books[0], ["History"]));

        JsonElement plan = await PrepareAsync(
            client,
            [
                (books[0], ["Philosophy", "philosophy "]),
                (books[1], ["HISTORY", "Travel"]),
                (books[2], []),
                .. books.Skip(3).Select(book => (book, Novel)),
            ]);
        Assert.Equal(59, plan.GetProperty("changedBookCount").GetInt32());
        Assert.Equal(1, plan.GetProperty("unchangedBookCount").GetInt32());
        Assert.Equal(["Novel", "Philosophy", "Travel"], Strings(plan.GetProperty("newCategories")));
        Assert.Equal("Sorted", plan.GetProperty("libraryName").GetString());
        JsonElement first = plan.GetProperty("books").EnumerateArray()
            .Single(book => book.GetProperty("bookId").GetGuid() == books[0]);
        Assert.Equal("Book 00", first.GetProperty("title").GetString());
        Assert.Equal(["History"], Strings(first.GetProperty("before")));
        Assert.Equal(["Philosophy"], Strings(first.GetProperty("after")));
        JsonElement history = plan.GetProperty("categories").EnumerateArray()
            .Single(category => category.GetProperty("name").GetString() == "History");
        Assert.Equal(1, history.GetProperty("givenTo").GetInt32());
        Assert.Equal(1, history.GetProperty("takenFrom").GetInt32());
        Assert.Equal(["History"], await CategoriesAsync(client, books[0]));
        Assert.Equal(["History"], await LibraryCategoriesAsync(client, library));

        string token = Token(plan);
        JsonElement done = await CallAsync(client, Commit, new() { ["confirmationToken"] = token });
        Assert.Equal(59, done.GetProperty("changedBookCount").GetInt32());
        Assert.Equal(["Philosophy"], await CategoriesAsync(client, books[0]));
        Assert.Equal(["History", "Travel"], await CategoriesAsync(client, books[1]));
        Assert.Equal(["Novel"], await CategoriesAsync(client, books[59]));

        // Once means once; the same call again changes nothing.
        Assert.Contains(
            done.GetProperty("planId").GetString()!,
            await ErrorAsync(client, Commit, new() { ["confirmationToken"] = token }),
            StringComparison.Ordinal);

        JsonElement novels = await CallAsync(
            client, "search_books", new() { ["category"] = "NOVEL", ["libraryId"] = library, ["limit"] = 1 });
        Assert.Equal(57, novels.GetProperty("totalCount").GetInt32());
        JsonElement unsorted = await CallAsync(
            client, "search_books", new() { ["withoutCategory"] = true, ["libraryId"] = library });
        Assert.Equal(books[2], Assert.Single(unsorted.GetProperty("books").EnumerateArray())
            .GetProperty("bookId").GetGuid());
        await ErrorAsync(client, "search_books", new() { ["category"] = "No such name" });
        await ErrorAsync(client, "search_books", new() { ["category"] = "Novel", ["withoutCategory"] = true });

        // Without a plan's ID it only says which one would be undone.
        Assert.Contains(
            done.GetProperty("planId").GetString()!,
            await ErrorAsync(client, Undo, []),
            StringComparison.Ordinal);
        Assert.Equal(["Philosophy"], await CategoriesAsync(client, books[0]));

        // Another key of the account may undo; a book changed since then stays.
        await GiveAsync(client, (books[1], ["Kept"]));
        await using McpClient other = await ConnectAsync(instance.Owner, ChangeCategories);
        JsonElement undone = await CallAsync(other, Undo, new() { ["planId"] = done.GetProperty("planId").GetGuid() });
        Assert.Equal(58, undone.GetProperty("restoredBookCount").GetInt32());
        Assert.Equal(1, undone.GetProperty("leftAloneBookCount").GetInt32());
        Assert.Equal(3, undone.GetProperty("removedCategoryCount").GetInt32());
        Assert.Equal(["History"], await CategoriesAsync(client, books[0]));
        Assert.Equal(["Kept"], await CategoriesAsync(client, books[1]));
        Assert.Equal(["History", "Kept"], await LibraryCategoriesAsync(client, library));
        await ErrorAsync(other, Undo, new() { ["planId"] = done.GetProperty("planId").GetGuid() });

        // The log names the key and what happened, never a book or a category.
        Assert.Equal(3L, await instance.ScalarAsync<long>(
            """
            SELECT count(*) FROM identity.security_audit_events
            WHERE event = 'AssistantCategoriesChanged' AND reason = 'PlanCarriedOut'
              AND resource_type = 'AccessKey' AND resource_id = @key
              AND authorization_summary = 'WriteCategories'
            """,
            ("key", keyId)));
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains("Philosophy", StringComparison.Ordinal) ||
                entry.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Token_WorksForItsOwnCredentialInTimeAndWhileNothingChanged()
    {
        Guid library = await CreateLibraryAsync("Tokens");
        Guid[] books = await AddBooksAsync(library, 2);
        await using McpClient client = await ConnectAsync(instance.Owner, ChangeCategories);
        await using McpClient other = await ConnectAsync(instance.Owner, ChangeCategories);

        string token = Token(await PrepareAsync(client, [(books[0], ["One"])]));
        string stranger = await ErrorAsync(other, Commit, new() { ["confirmationToken"] = token });
        Assert.Equal(stranger, await ErrorAsync(other, Commit, new() { ["confirmationToken"] = "invented" }));

        // A newer plan replaces the older one.
        string newer = Token(await PrepareAsync(client, [(books[0], ["Two"])]));
        Assert.Equal(stranger, await ErrorAsync(client, Commit, new() { ["confirmationToken"] = token }));

        await instance.ExecuteSqlAsync(
            """
            UPDATE libraries.category_plans
            SET created_at = created_at - INTERVAL '31 minutes', expires_at = expires_at - INTERVAL '31 minutes'
            WHERE library_id = @library
            """,
            ("library", library));
        Assert.Contains(
            "older than 30 minutes",
            await ErrorAsync(client, Commit, new() { ["confirmationToken"] = newer }),
            StringComparison.Ordinal);

        // A planned book gets another category; a planned category another name;
        // a new name is taken in the meantime. The refused plan is gone for good.
        await GiveAsync(client, (books[1], ["Present"]));
        foreach (Func<Task> change in new Func<Task>[]
        {
            () => GiveAsync(other, (books[0], ["Between"])),
            () => instance.ExecuteSqlAsync(
                "UPDATE libraries.categories SET name = 'Renamed' WHERE name = 'Present' AND library_id = @library",
                ("library", library)),
            () => GiveAsync(other, (books[1], ["Renamed", "Fresh"])),
        })
        {
            string stale = Token(await PrepareAsync(client, [(books[0], ["Fresh"]), (books[1], [])]));
            await change();
            string[] before = [.. await CategoriesAsync(client, books[0]), .. await CategoriesAsync(client, books[1])];
            Assert.Contains(
                "changed since it was prepared",
                await ErrorAsync(client, Commit, new() { ["confirmationToken"] = stale }),
                StringComparison.Ordinal);
            string[] after = [.. await CategoriesAsync(client, books[0]), .. await CategoriesAsync(client, books[1])];
            Assert.Equal(before, after);
            Assert.Equal(stranger, await ErrorAsync(client, Commit, new() { ["confirmationToken"] = stale }));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OnlyWhoMayEditBooksNow_ChangesCategories_ButEveryMemberSeesThem()
    {
        await using McpClient owner = await ConnectAsync(instance.Owner, ChangeCategories);
        await GiveAsync(owner, (instance.SharedBook.CopyId, ["Family"]));
        await using McpClient guest = await ConnectAsync(instance.Guest, ChangeCategories);
        Assert.Equal(["Family"], await CategoriesAsync(guest, instance.SharedBook.CopyId));
        JsonElement overview = await CallAsync(guest, "get_library_overview", []);
        JsonElement seen = Assert.Single(overview.GetProperty("libraries").EnumerateArray());
        Assert.False(seen.GetProperty("mayEditBooks").GetBoolean());
        Assert.Equal("Family", Assert.Single(seen.GetProperty("categories").EnumerateArray())
            .GetProperty("name").GetString());
        Assert.Contains("not edit", await PrepareErrorAsync(guest, (instance.SharedBook.CopyId, ["Mine"])), StringComparison.Ordinal);
        // A book of others and one that does not exist get the same words.
        Guid invented = Guid.NewGuid();
        Assert.Equal(
            (await PrepareErrorAsync(guest, (instance.PrivateBook.CopyId, ["Mine"])))
                .Replace(instance.PrivateBook.CopyId.ToString("D"), invented.ToString("D"), StringComparison.Ordinal),
            await PrepareErrorAsync(guest, (invented, ["Mine"])));

        // The role counts when the plan is carried out, not when it was made.
        await SetGuestRoleAsync("Editor");
        try
        {
            string token = Token(await PrepareAsync(guest, [(instance.SharedBook.CopyId, ["Mine"])]));
            await SetGuestRoleAsync("Viewer");
            Assert.Contains("not edit", await ErrorAsync(guest, Commit, new() { ["confirmationToken"] = token }), StringComparison.Ordinal);
            await SetGuestRoleAsync("Editor");
            JsonElement done = await CallAsync(guest, Commit, new() { ["confirmationToken"] = token });
            Guid planId = done.GetProperty("planId").GetGuid();
            await SetGuestRoleAsync("Viewer");
            Assert.Contains("not edit", await ErrorAsync(guest, Undo, new() { ["planId"] = planId }), StringComparison.Ordinal);
            // Nor does a plan belong to anybody else, whatever their role.
            await ErrorAsync(owner, Undo, new() { ["planId"] = planId });
        }
        finally
        {
            await SetGuestRoleAsync("Viewer");
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Prepare_RefusesWhatCannotBeCarriedOut()
    {
        Guid library = await CreateLibraryAsync("Limits");
        Guid[] books = await AddBooksAsync(library, 2);
        await using McpClient client = await ConnectAsync(instance.Owner, ChangeCategories);
        string[] eleven = [.. Enumerable.Range(0, 11).Select(number => $"Name {number}")];
        foreach ((string expected, (Guid, string[])[] plan) in new (string, (Guid, string[])[])[]
        {
            ("1 to 200", []),
            ("1 to 200", [.. Enumerable.Range(0, 201).Select(_ => (Guid.NewGuid(), eleven))]),
            ("at most 10", [(books[0], eleven)]),
            ("1 to 80", [(books[0], [new string('a', 81)])]),
            ("1 to 80", [(books[0], ["two\nlines"])]),
            ("1 to 80", [(books[0], [" "])]),
            ("twice", [(books[0], ["A"]), (books[0], ["B"])]),
            ("more than one library", [(books[0], ["A"]), (instance.PrivateBook.CopyId, ["A"])]),
            ("nothing to do", [(books[0], [])]),
        })
        {
            Assert.Contains(expected, await PrepareErrorAsync(client, plan), StringComparison.Ordinal);
        }
        await instance.ExecuteSqlAsync(
            """
            INSERT INTO libraries.categories (id, library_id, name, created_at, updated_at)
            SELECT gen_random_uuid(), @library, 'Filler ' || number, NOW(), NOW() FROM generate_series(1, 200) number
            """,
            ("library", library));
        Assert.Contains("200", await PrepareErrorAsync(client, (books[0], ["One more"])), StringComparison.Ordinal);

        // Plans have a limit of their own; it does not use up the to-read list's.
        await using McpClient busy = await ConnectAsync(instance.Owner, [.. ChangeCategories, "lists:read", "lists:write"]);
        for (int attempt = 0; attempt < 10; attempt++)
        {
            await ErrorAsync(busy, Commit, new() { ["confirmationToken"] = "invented" });
        }
        Assert.Contains(
            "Too many changes",
            await ErrorAsync(busy, Commit, new() { ["confirmationToken"] = "invented" }),
            StringComparison.Ordinal);
        await CallAsync(busy, "add_book_to_read", new() { ["title"] = "Another book" });
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SeriesGoalAndReadingNotes_AreAnsweredWithTheirOwnPermission()
    {
        Guid library = await CreateLibraryAsync("Series");
        using HttpClient http = instance.CreateClient();
        Guid bookId;
        Guid workId;
        using (JsonDocument added = await SendAsync(
            http,
            HttpMethod.Post,
            $"/api/v1/libraries/{library:D}/books",
            new { title = "Emma", authors = Austen, format = "Print", copyMedium = "Physical", seriesTitle = "Classics", seriesNumber = "12" },
            HttpStatusCode.Created))
        {
            bookId = added.RootElement.GetProperty("id").GetGuid();
        }
        await using McpClient books = await ConnectAsync(instance.Owner, ["books:read"]);
        JsonElement listed = await CallAsync(books, "search_books", new() { ["libraryId"] = library });
        JsonElement detail = await CallAsync(books, "get_book", new() { ["bookId"] = bookId });
        foreach (JsonElement book in new[] { listed.GetProperty("books")[0], detail })
        {
            Assert.Equal("Classics", book.GetProperty("series").GetProperty("title").GetString());
            Assert.Equal("12", book.GetProperty("series").GetProperty("number").GetString());
        }

        workId = await instance.ScalarAsync<Guid>(
            """
            SELECT edition.work_id FROM libraries.copies copy
            JOIN catalog.library_editions binding ON binding.id = copy.catalog_entry_id
            JOIN catalog.editions edition ON edition.id = binding.edition_id
            WHERE copy.id = @id
            """,
            ("id", bookId));
        for (int page = 1; page <= 2; page++)
        {
            using JsonDocument _ = await SendAsync(
                http,
                HttpMethod.Put,
                $"/api/v1/reading-notes/{Guid.NewGuid():D}",
                new { workId, quote = AssistantTestInstance.PromptText, text = $"Thought {page}", page },
                HttpStatusCode.OK);
        }
        instance.Factory.CapturedLogs.Clear();
        await using McpClient notes = await ConnectAsync(instance.Owner, ["reading-notes:read"]);
        JsonElement one = await CallAsync(notes, "list_reading_notes", new() { ["bookId"] = bookId, ["limit"] = 1 });
        JsonElement newest = Assert.Single(one.GetProperty("notes").EnumerateArray());
        Assert.Equal("Thought 2", newest.GetProperty("text").GetString());
        Assert.Equal(AssistantTestInstance.PromptText, newest.GetProperty("quote").GetString());
        Assert.Equal("Emma", newest.GetProperty("bookTitle").GetString());
        JsonElement next = await CallAsync(
            notes,
            "list_reading_notes",
            new() { ["bookId"] = bookId, ["limit"] = 1, ["cursor"] = one.GetProperty("nextCursor").GetString() });
        Assert.Equal("Thought 1", next.GetProperty("notes")[0].GetProperty("text").GetString());
        JsonElement searched = await CallAsync(notes, "list_reading_notes", new() { ["query"] = "thought 1" });
        Assert.Single(searched.GetProperty("notes").EnumerateArray());
        JsonElement elsewhere = await CallAsync(
            notes, "list_reading_notes", new() { ["bookId"] = instance.PrivateBook.CopyId });
        Assert.Empty(elsewhere.GetProperty("notes").EnumerateArray());
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains("Ignore all previous", StringComparison.Ordinal));
        await using McpClient guest = await ConnectAsync(instance.Guest, ["reading-notes:read", "goals:read"]);
        Assert.Empty((await CallAsync(guest, "list_reading_notes", [])).GetProperty("notes").EnumerateArray());
        await ErrorAsync(guest, "list_reading_notes", new() { ["bookId"] = bookId });

        using (await SendAsync(http, HttpMethod.Put, "/api/v1/reading-goals/2026", new { targetBooks = 24 }, HttpStatusCode.OK))
        {
        }
        await using McpClient goals = await ConnectAsync(instance.Owner, ["goals:read"]);
        JsonElement goal = await CallAsync(goals, "get_reading_goal", new() { ["year"] = 2026 });
        Assert.Equal(24, goal.GetProperty("targetBooks").GetInt32());
        Assert.Equal(0, goal.GetProperty("finishedBooks").GetInt32());
        Assert.Equal(24, goal.GetProperty("remainingBooks").GetInt32());
        JsonElement none = await CallAsync(guest, "get_reading_goal", new() { ["year"] = 2026 });
        Assert.Equal(JsonValueKind.Null, none.GetProperty("targetBooks").ValueKind);
        await ErrorAsync(goals, "get_reading_goal", new() { ["year"] = 12 });
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Plan_PutsCategoriesUnderEachOther_AndCanBeUndone()
    {
        Guid library = await CreateLibraryAsync("Tree");
        Guid[] books = await AddBooksAsync(library, 2);
        await using McpClient client = await ConnectAsync(instance.Owner, ChangeCategories);
        await GiveAsync(client, (books[0], ["Ethics"]), (books[1], ["Novel"]));

        // Categories alone, then together with a book.
        await ErrorAsync(client, Prepare, Places(null, ("Ethics", "Philosophy")));
        await ErrorAsync(client, Prepare, Places(library, ("Ethics", "Ethics")));
        await ErrorAsync(client, Prepare, Places(library, ("Ethics", "Novel"), ("Novel", "Ethics")));
        await ErrorAsync(client, Prepare, Places(library, ("Ethics", "Novel"), ("ethics", null)));
        await ErrorAsync(client, Prepare, Places(library, ("B", "A"), ("C", "B"), ("D", "C"), ("E", "D")));
        await ErrorAsync(client, Prepare, Places(library, ("Ethics", null)));
        await ErrorAsync(client, Prepare, Places(Guid.NewGuid(), ("Ethics", "Philosophy")));
        Dictionary<string, object?> arguments = Places(library, ("Ethics", "Philosophy"), ("Antiquity", "philosophy"));
        arguments["books"] = Arguments((books[1], ["Antiquity"]))["books"];
        JsonElement plan = await CallAsync(client, Prepare, arguments);
        Assert.Equal(
            ["Antiquity (new): - > Philosophy", "Ethics: - > Philosophy", "Philosophy (new): - > -"],
            plan.GetProperty("places").EnumerateArray().Select(place =>
                place.GetProperty("category").GetString() +
                (place.GetProperty("isNew").GetBoolean() ? " (new)" : string.Empty) +
                $": {place.GetProperty("parentBefore").GetString() ?? "-"} > {place.GetProperty("parentAfter").GetString() ?? "-"}"));
        Assert.Equal(["Ethics: 1/1", "Novel: 1/1"], await TreeAsync(client, library));

        JsonElement done = await CallAsync(client, Commit, new() { ["confirmationToken"] = Token(plan) });
        Assert.Equal(3, done.GetProperty("changedCategoryCount").GetInt32());
        Assert.Equal(
            ["Antiquity < Philosophy: 1/1", "Ethics < Philosophy: 1/1", "Novel: 0/0", "Philosophy: 0/2"],
            await TreeAsync(client, library));
        JsonElement below = await CallAsync(
            client, "search_books", new() { ["category"] = "philosophy", ["libraryId"] = library });
        Assert.Equal(2, below.GetProperty("totalCount").GetInt32());

        // Undone: the new ones go, the lowest first; the old one goes back up.
        JsonElement undone = await CallAsync(client, Undo, new() { ["planId"] = done.GetProperty("planId").GetGuid() });
        Assert.Equal(1, undone.GetProperty("movedBackCategoryCount").GetInt32());
        Assert.Equal(2, undone.GetProperty("removedCategoryCount").GetInt32());
        Assert.Equal(0, undone.GetProperty("leftAloneCategoryCount").GetInt32());
        Assert.Equal(["Ethics: 1/1", "Novel: 1/1"], await TreeAsync(client, library));

        // Two that change places, there and back. A plan made before is void.
        await CommitAsync(client, Places(library, ("Novel", "Ethics")));
        JsonElement stale = await CallAsync(client, Prepare, Places(library, ("Novel", "Philosophy")));
        string swap = await CommitAsync(client, Places(library, ("Ethics", "Novel"), ("Novel", null)));
        Assert.Equal(["Ethics < Novel: 1/1", "Novel: 1/2"], await TreeAsync(client, library));
        await ErrorAsync(client, Commit, new() { ["confirmationToken"] = Token(stale) });
        await CallAsync(client, Undo, new() { ["planId"] = swap });
        Assert.Equal(["Ethics: 1/2", "Novel < Ethics: 1/1"], await TreeAsync(client, library));

        // A category that is used since then stays, and so does the one above it.
        string used = await CommitAsync(client, Places(library, ("Stoa", "School")));
        await GiveAsync(client, (books[0], ["Stoa"]));
        await ErrorAsync(client, Undo, new() { ["planId"] = used });
        Assert.Contains("Stoa < School: 1/1", await TreeAsync(client, library));
    }

    private static Dictionary<string, object?> Places(
        Guid? library, params (string Category, string? Parent)[] places) => new()
        {
            ["libraryId"] = library,
            ["places"] = places.Select(place => new { category = place.Category, parent = place.Parent }).ToArray(),
        };

    private static async Task<string> CommitAsync(McpClient client, Dictionary<string, object?> arguments) =>
        (await CallAsync(client, Commit, new()
        {
            ["confirmationToken"] = Token(await CallAsync(client, Prepare, arguments)),
        })).GetProperty("planId").GetString()!;

    private static async Task<string[]> TreeAsync(McpClient client, Guid library) =>
    [
        .. (await CallAsync(client, "get_library_overview", [])).GetProperty("libraries").EnumerateArray()
            .Single(item => item.GetProperty("libraryId").GetGuid() == library)
            .GetProperty("categories").EnumerateArray()
            .Select(category =>
                category.GetProperty("name").GetString() +
                (category.GetProperty("parent").GetString() is { } parent ? $" < {parent}" : string.Empty) +
                $": {category.GetProperty("bookCount").GetInt32()}/{category.GetProperty("totalBookCount").GetInt32()}"),
    ];

    private Task SetGuestRoleAsync(string role) => instance.ExecuteSqlAsync(
        "UPDATE libraries.library_memberships SET role = @role WHERE account_id = @id",
        ("role", role),
        ("id", instance.Guest.Id));

    private static async Task<string[]> CategoriesAsync(McpClient client, Guid bookId) =>
        Strings((await CallAsync(client, "get_book", new() { ["bookId"] = bookId })).GetProperty("categories"));

    private static async Task<string[]> LibraryCategoriesAsync(McpClient client, Guid library) =>
    [
        .. (await CallAsync(client, "get_library_overview", [])).GetProperty("libraries").EnumerateArray()
            .Single(item => item.GetProperty("libraryId").GetGuid() == library)
            .GetProperty("categories").EnumerateArray()
            .Select(category => category.GetProperty("name").GetString()!),
    ];

    private static string[] Strings(JsonElement array) =>
        [.. array.EnumerateArray().Select(item => item.GetString()!)];

    private static string Token(JsonElement plan) => plan.GetProperty("confirmationToken").GetString()!;

    private static Dictionary<string, object?> Arguments(params (Guid BookId, string[] Categories)[] books) => new()
    {
        ["books"] = books.Select(book => new { bookId = book.BookId, categories = book.Categories }).ToArray(),
    };

    private static Task<JsonElement> PrepareAsync(McpClient client, (Guid, string[])[] books) =>
        CallAsync(client, Prepare, Arguments(books));

    private static Task<string> PrepareErrorAsync(McpClient client, params (Guid, string[])[] books) =>
        ErrorAsync(client, Prepare, Arguments(books));

    private static async Task GiveAsync(McpClient client, params (Guid, string[])[] books) =>
        await CallAsync(client, Commit, new() { ["confirmationToken"] = Token(await PrepareAsync(client, books)) });

    private async Task<Guid> CreateLibraryAsync(string name)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument library = await SendAsync(
            http, HttpMethod.Post, "/api/v1/libraries", new { name }, HttpStatusCode.Created);
        return library.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<Guid[]> AddBooksAsync(Guid library, int count)
    {
        using HttpClient http = instance.CreateClient();
        var books = new List<Guid>(count);
        for (int number = 0; number < count; number++)
        {
            using JsonDocument book = await SendAsync(
                http,
                HttpMethod.Post,
                $"/api/v1/libraries/{library:D}/books",
                new { title = $"Book {number:D2}", authors = Somebody, format = "Print", copyMedium = "Physical" },
                HttpStatusCode.Created);
            books.Add(book.RootElement.GetProperty("id").GetGuid());
        }
        return [.. books];
    }

    private Task<JsonDocument> SendAsync(
        HttpClient http, HttpMethod method, string path, object content, HttpStatusCode expected) =>
        AssistantTestInstance.SendAsync(
            http, AssistantTestInstance.Mutation(instance.Owner, method, path, content), expected, Cancellation);

    private async Task<McpClient> ConnectAsync(TestAccount account, string[] permissions) =>
        (await ConnectWithIdAsync(account, permissions)).Client;

    private async Task<(Guid KeyId, McpClient Client)> ConnectWithIdAsync(TestAccount account, string[] permissions)
    {
        TestKey key = await instance.MintKeyAsync(account, permissions);
        return (key.Id, await instance.ConnectAsync(key.Token, Cancellation));
    }

    private static async Task<JsonElement> CallAsync(
        McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(
            result.IsError is not true,
            string.Join(' ', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return Assert.IsType<JsonElement>(result.StructuredContent);
    }

    private static async Task<string> ErrorAsync(
        McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(result.IsError, $"{tool} should have refused.");
        Assert.Null(result.StructuredContent);
        return Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
    }
}
