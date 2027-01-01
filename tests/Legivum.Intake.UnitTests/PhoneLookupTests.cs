using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Features;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

// A phone without a server asks Open Library by itself. The same answers of
// Open Library go through the server's code here and through the phone's code in
// apps/web/src/local/internet/bookLookup.unit.test.ts, and both must come to what
// the file says. After a wanted change of the rules, write it anew with
// LEGIVUM_WRITE_PHONE_ANSWERS=1 and make the phone agree.
public sealed class PhoneLookupTests
{
    private const string TextPath = "/intake/books?text=";
    private const string IsbnPath = "/intake/isbn/";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task Server_AnswersWhatThePhoneIsComparedWith()
    {
        string path = CasesPath();
        JsonObject file = JsonNode.Parse(
            await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!.AsObject();
        bool write = Environment.GetEnvironmentVariable("LEGIVUM_WRITE_PHONE_ANSWERS") == "1";
        var different = new List<string>();
        foreach (JsonObject item in file["cases"]!.AsArray().OfType<JsonObject>())
        {
            var handler = new RecordedAnswers(
                (item["answers"] ?? file["answers"])!.AsObject());
            JsonObject actual = await AnswerAsync(item["ask"]!.GetValue<string>(), handler);
            actual["asked"] = new JsonArray([.. handler.Asked.Select(asked => JsonValue.Create(asked))]);
            if (write)
            {
                item["expected"] = actual;
            }
            else if (!JsonNode.DeepEquals(item["expected"], JsonNode.Parse(actual.ToJsonString())))
            {
                different.Add($"{item["name"]}: {actual.ToJsonString(Readable)}");
            }
        }
        if (write)
        {
            await File.WriteAllTextAsync(
                path,
                file.ToJsonString(Readable) + "\n",
                TestContext.Current.CancellationToken);
        }
        Assert.Empty(different);
    }

    // What the endpoints do before and after the services.
    private static async Task<JsonObject> AnswerAsync(string ask, RecordedAnswers handler)
    {
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://openlibrary.org/") };
        var openLibrary = new OpenLibraryIsbnMetadataProvider(
            client,
            Options.Create(new OpenLibraryOptions { Enabled = true }),
            OpenLibraryRequestGate.ForTests(TimeSpan.Zero, TimeSpan.FromSeconds(10), 4));
        var shared = new EmptySharedCatalog();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        if (ask.StartsWith(IsbnPath, StringComparison.Ordinal))
        {
            return CatalogIsbnValidator.TryCanonicalize(
                Uri.UnescapeDataString(ask[IsbnPath.Length..]),
                out string isbn)
                ? Answer(await new IsbnIntakeLookupService(
                    shared,
                    new CompositeIsbnMetadataProvider([openLibrary])).LookupAsync(isbn, cancellationToken))
                : Refusal("legivum.intake.isbn_invalid");
        }
        string text = Uri.UnescapeDataString(ask[TextPath.Length..]);
        return string.IsNullOrWhiteSpace(text) || text.Length > BookText.MaximumInputLength
            ? Refusal("legivum.intake.text_invalid")
            : Answer(await new BookTextSearchService(shared, [openLibrary]).SearchAsync(text, cancellationToken));
    }

    private static JsonObject Answer<T>(T body) =>
        new() { ["status"] = 200, ["body"] = JsonSerializer.SerializeToNode(body, Web) };

    private static JsonObject Refusal(string code) => new() { ["status"] = 400, ["code"] = code };

    private static string CasesPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Legivum.slnx")))
        {
            directory = directory.Parent;
        }
        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("No repository."),
            "apps", "web", "src", "local", "test", "openLibraryCases.json");
    }

    private sealed class RecordedAnswers(JsonObject answers) : HttpMessageHandler
    {
        internal ConcurrentQueue<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.PathAndQuery;
            Asked.Enqueue(path);
            JsonObject answer = answers[path]?.AsObject() ??
                throw new InvalidOperationException($"No recorded answer: {path}");
            int status = answer["status"]!.GetValue<int>();
            if (status == 0)
            {
                throw new HttpRequestException("No connection.");
            }
            JsonNode body = answer["body"]!;
            var blanks = new string(' ', answer["blanks"]?.GetValue<int>() ?? 0);
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(
                    (body is JsonValue value ? value.GetValue<string>() : body.ToJsonString()) + blanks,
                    Encoding.UTF8,
                    "application/json"),
            };
            if (answer["location"]?.GetValue<string>() is { } location)
            {
                response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
            }
            return Task.FromResult(response);
        }
    }

    private sealed class EmptySharedCatalog : ISharedCatalogEditionSearchReader
    {
        public Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
            SharedCatalogEditionSearchQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SharedCatalogEditionSearchItem>>([]);
    }
}
