using System.Diagnostics;
using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class OpenLibraryIsbnMetadataProviderTests
{
    [Fact]
    public void ProductionRequestGate_AllowsSlowProviderWithinFiniteDeadline()
    {
        using OpenLibraryRequestGate gate = OpenLibraryRequestGate.OneRequestPerSecond();

        Assert.Equal(TimeSpan.FromSeconds(15), gate.TotalLookupTimeout);
    }

    [Fact]
    public void Options_DefaultToEnabledAndAcceptOnlySafeOptionalContact()
    {
        var defaults = new OpenLibraryOptions();

        Assert.True(defaults.Enabled);
        Assert.True(OpenLibraryOptions.HasValidContact(defaults));
        Assert.True(OpenLibraryOptions.IsValidContact("mailto:operator@example.com"));
        Assert.True(OpenLibraryOptions.IsValidContact("https://example.com/contact"));
        Assert.False(OpenLibraryOptions.IsValidContact("http://example.com/contact"));
        Assert.False(OpenLibraryOptions.IsValidContact("https://example.com\r\nInjected: value"));
    }

    [Fact]
    public async Task Lookup_WhenResponseIsValid_MapsOnlyAllowedFields()
    {
        const string json = """
            {"ISBN:9780140449143":{"url":"http://openlibrary.org/books/OL1M/The_Republic","title":"The Republic","subtitle":"A dialogue","authors":[{"name":"Plato","url":"/authors/OL1A"}],"publishers":[{"name":"Penguin"}],"publish_date":"2003","number_of_pages":416,"ignored":"canary"}}
            """;
        var handler = new StubHandler(_ => Response(json));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("The Republic", result.Candidate?.Title);
        Assert.Equal(["Plato"], result.Candidate?.Authors);
        Assert.Equal("Penguin", result.Candidate?.Publisher);
        Assert.Equal(2003, result.Candidate?.PublicationYear);
        Assert.Equal(416, result.Candidate?.PageCount);
        Assert.Null(result.Candidate?.Language);
        Assert.Equal("https://openlibrary.org/isbn/9780140449143", result.Candidate?.SourceUrl);
        Assert.Contains("bibkeys=ISBN%3A9780140449143", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("jscmd=data", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("format=json", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Equal("openlibrary.org", handler.LastRequestUri?.Host);
        Assert.Contains(
            "Legivum/1.0",
            handler.LastUserAgent,
            StringComparison.Ordinal);
        Assert.Contains(
            "https://github.com/legivum/legivum",
            handler.LastUserAgent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_WhenMissing_ReturnsStableNotFound()
    {
        var provider = CreateProvider(new StubHandler(_ => Response("{}")));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenLegacyEndpointMisses_UsesExactIsbnEdition()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/isbn/9786052954140.json" => new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://openlibrary.org/books/OL35374812M.json") },
            },
            "/books/OL35374812M.json" => Response("""
                {"title":"Usta ve Margarita","publishers":["Türkiye Is Bankasi Kültür Yayinlari"],"publish_date":"Oct 28, 2018","number_of_pages":520,"isbn_13":["9786052954140"]}
                """),
            "/search.json" => Response("""
                {"docs":[{"title":"Usta ve Margarita","author_name":["Mihail Bulgakov"],"isbn":["9786052954140"],"language":["tur"]}]}
                """),
            _ => throw new InvalidOperationException("Unexpected catalog request."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("Usta ve Margarita", result.Candidate?.Title);
        Assert.Equal("Türkiye Is Bankasi Kültür Yayinlari", result.Candidate?.Publisher);
        Assert.Equal(["Mihail Bulgakov"], result.Candidate?.Authors);
        Assert.Equal("tur", result.Candidate?.Language);
        Assert.Equal(2018, result.Candidate?.PublicationYear);
        Assert.Equal(520, result.Candidate?.PageCount);
        Assert.Equal(4, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenEditionIsValidButSearchEnrichmentFails_PreservesEdition()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => Response("{}"),
            "/isbn/9786052954140.json" => Response("""
                {"title":"Usta ve Margarita","publishers":["Türkiye Is Bankasi Kültür Yayinlari"],"isbn_13":["9786052954140"]}
                """),
            "/search.json" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            _ => throw new InvalidOperationException("Unexpected catalog request."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("Usta ve Margarita", result.Candidate?.Title);
        Assert.Empty(result.Candidate?.Authors ?? []);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenEditionEndpointMisses_UsesExactIsbnSearchFallback()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => Response("{}"),
            "/isbn/9786052954140.json" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/search.json" => Response("""
                {"docs":[{"title":"Usta ve Margarita","author_name":["Mihail Bulgakov"],"publisher":["Türkiye İş Bankası Kültür Yayınları"],"first_publish_year":2018,"number_of_pages_median":520,"isbn":["9786052954140"],"language":["tur"]}]}
                """),
            _ => throw new InvalidOperationException("Unexpected catalog request."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("Usta ve Margarita", result.Candidate?.Title);
        Assert.Equal(["Mihail Bulgakov"], result.Candidate?.Authors);
        Assert.Equal("Türkiye İş Bankası Kültür Yayınları", result.Candidate?.Publisher);
        Assert.Equal(2018, result.Candidate?.PublicationYear);
        Assert.Equal(520, result.Candidate?.PageCount);
        Assert.Equal("tur", result.Candidate?.Language);
        Assert.Contains("isbn=9786052954140", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("limit=10", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenSearchFallbackHasNoExactIsbn_DoesNotSuggestWrongBook()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => Response("{}"),
            "/isbn/9786052954140.json" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/search.json" => Response("""
                {"docs":[{"title":"Wrong edition","isbn":["9780140449143"]}]}
                """),
            _ => throw new InvalidOperationException("Unexpected catalog request."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Null(result.Candidate);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenIsbnRedirectLeavesOpenLibrary_DoesNotFollow()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/isbn/9786052954140.json" => new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://attacker.example/books/OL1M.json") },
            },
            _ => throw new InvalidOperationException("Unsafe redirect was followed."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenEditionHasDifferentIsbn_DoesNotSuggestWrongBook()
    {
        var handler = new StubHandler(request => request.RequestUri?.AbsolutePath switch
        {
            "/api/books" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/isbn/9786052954140.json" => new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://openlibrary.org/books/OL35374812M.json") },
            },
            "/books/OL35374812M.json" => Response("""
                {"title":"Wrong edition","isbn_13":["9780140449143"]}
                """),
            "/search.json" => Response("{\"docs\":[]}"),
            _ => throw new InvalidOperationException("Unexpected catalog request."),
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786052954140",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{\"ISBN:9780140449143\":{\"title\":42}}")]
    public async Task Lookup_WhenPayloadIsMalformed_ReturnsStableUnavailable(string json)
    {
        var provider = CreateProvider(new StubHandler(_ => Response(json)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenPayloadExceedsBound_ReturnsStableUnavailable()
    {
        string json = "{\"padding\":\"" +
            new string('x', OpenLibraryIsbnMetadataProvider.MaximumResponseBytes) + "\"}";
        var provider = CreateProvider(new StubHandler(_ => Response(json)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Lookup_WhenProviderRedirects_DoesNotFollowRedirect()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("https://attacker.example/payload") },
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenProviderExceedsTimeout_ReturnsStableUnavailable()
    {
        var provider = CreateProvider(new DelayedHandler());

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Lookup_WhenCallerCancels_PropagatesCancellation()
    {
        var provider = CreateProvider(new DelayedHandler());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.LookupAsync("9780140449143", cancellation.Token));
    }

    [Fact]
    public async Task Lookup_WhenAdmissionCapacityIsExhausted_ReturnsUnavailablePromptly()
    {
        var handler = new BlockingHandler();
        using OpenLibraryRequestGate gate = OpenLibraryRequestGate.ForTests(
            minimumInterval: TimeSpan.Zero,
            totalLookupTimeout: TimeSpan.FromSeconds(2),
            maximumConcurrentLookups: 1);
        var provider = CreateProvider(handler, gate);
        Task<IsbnMetadataProviderResult> admitted = provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);
        await handler.RequestStarted.WaitAsync(TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        Task<IsbnMetadataProviderResult>[] overflow = Enumerable.Range(0, 50)
            .Select(_ => provider.LookupAsync(
                "9780140449143",
                TestContext.Current.CancellationToken))
            .ToArray();
        IsbnMetadataProviderResult[] overflowResults = await Task.WhenAll(overflow);
        stopwatch.Stop();

        Assert.All(
            overflowResults,
            result => Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
        Assert.Equal(1, handler.RequestCount);

        handler.Release();
        Assert.Equal(
            IsbnMetadataProviderStatus.NotFound,
            (await admitted).Status);
    }

    [Fact]
    public async Task Lookup_TotalDeadlineIncludesRequestGateWait()
    {
        var handler = new StubHandler(_ => Response("{}"));
        using OpenLibraryRequestGate gate = OpenLibraryRequestGate.ForTests(
            minimumInterval: TimeSpan.FromSeconds(5),
            totalLookupTimeout: TimeSpan.FromMilliseconds(150),
            maximumConcurrentLookups: 2);
        var provider = CreateProvider(handler, gate);
        Assert.Equal(
            IsbnMetadataProviderStatus.NotFound,
            (await provider.LookupAsync(
                "9780140449143",
                TestContext.Current.CancellationToken)).Status);

        var stopwatch = Stopwatch.StartNew();
        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.InRange(
            stopwatch.Elapsed,
            TimeSpan.FromMilliseconds(75),
            TimeSpan.FromSeconds(2));
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task RequestGate_WhenQueuedAdmissionIsCanceled_ReleasesCapacity()
    {
        using OpenLibraryRequestGate gate = OpenLibraryRequestGate.ForTests(
            minimumInterval: TimeSpan.FromMilliseconds(200),
            totalLookupTimeout: TimeSpan.FromSeconds(1),
            maximumConcurrentLookups: 1);
        MetadataSourceRequestGate.RequestLease? first =
            await gate.TryAcquireAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(first);
        first.Dispose();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(25));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await gate.TryAcquireAsync(cancellation.Token));

        await Task.Delay(
            TimeSpan.FromMilliseconds(250),
            TestContext.Current.CancellationToken);
        MetadataSourceRequestGate.RequestLease? recovered =
            await gate.TryAcquireAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(recovered);
        recovered.Dispose();
    }

    [Fact]
    public async Task Search_AsksForATitleWithItsAuthorAndReadsTheClosestEdition()
    {
        var handler = new StubHandler(_ => Response(
            """
            {"docs":[{"title":"O Alquimista","author_name":["Paulo Coelho"],"editions":{"docs":[{
              "title":"Simyacı.","isbn":["9755106820","9789755106823"],"publisher":["Can Yayınları"],
              "publish_date":["January 1, 1996"],"language":["tur"]}]}},
             {"title":null}]}
            """));
        OpenLibraryIsbnMetadataProvider provider = CreateProvider(handler);

        IReadOnlyList<IntakeBookCandidate>? found = await provider.SearchAsync(
            ["SİMYACI", "Coelho"],
            TestContext.Current.CancellationToken);

        IntakeBookCandidate book = Assert.Single(found!);
        Assert.Equal("Simyacı", book.Title);
        Assert.Equal("9789755106823", book.Isbn);
        Assert.Equal("Can Yayınları", book.Publisher);
        Assert.Equal(1996, book.PublicationYear);
        Assert.Equal(["Paulo Coelho"], book.Authors);
        Assert.Equal(
            "(alternative_title:(simyaci OR coelho) AND author_name:(simyaci OR coelho)) OR (simyaci AND coelho)",
            SearchQuery(handler.LastRequestUri!));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Search_FindsAMisreadTitleByItsAuthorWithoutAskingForAnyWord()
    {
        var handler = new StubHandler(_ => Response(SearchAnswer("The Time Machine", "H. G. Wells")));

        IReadOnlyList<IntakeBookCandidate>? found = await CreateProvider(handler).SearchAsync(
            ["TIME", "MACHLNE", "WELLS"], TestContext.Current.CancellationToken);

        Assert.Equal("The Time Machine", Assert.Single(found!).Title);
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("""{"docs":[]}""")]
    [InlineData("""{"docs":[{"title":"Unrelated","author_name":["Kurk Someone"]}]}""")]
    public async Task Search_AsksForAnyWordWhenNoTitleFits(string firstAnswer)
    {
        var queries = new List<string>();
        var handler = new StubHandler(request =>
        {
            queries.Add(SearchQuery(request.RequestUri!));
            return Response(queries.Count == 1
                ? firstAnswer
                : SearchAnswer("Kürk Mantolu Madonna", "Sabahattin Ali"));
        });

        IReadOnlyList<IntakeBookCandidate>? found = await CreateProvider(handler).SearchAsync(
            ["Kürk", "Mantolu", "Modonna"], TestContext.Current.CancellationToken);

        Assert.Equal("Kürk Mantolu Madonna", Assert.Single(found!).Title);
        Assert.Equal(2, queries.Count);
        Assert.Equal("kurk OR mantolu OR modonna", queries[1]);
    }

    [Theory]
    [InlineData(true, "Simyacı")]
    [InlineData(false, "Paulo Coelho")]
    public async Task Search_AsksForTheBooksOfAnAuthorSeenAlone(bool answersAgain, string title)
    {
        var queries = new List<string>();
        var handler = new StubHandler(request =>
        {
            queries.Add(SearchQuery(request.RequestUri!));
            return queries.Count == 1 ? Response(SearchAnswer("Paulo Coelho", "Paulo Coelho"))
                : answersAgain ? Response(SearchAnswer("Simyacı", "Paulo Coelho"))
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        IReadOnlyList<IntakeBookCandidate>? found = await CreateProvider(handler).SearchAsync(
            ["PAuro", "COELHO"], TestContext.Current.CancellationToken);

        Assert.Equal(title, Assert.Single(found!).Title);
        Assert.Equal(2, queries.Count);
        Assert.Equal("author_name:(paulo AND coelho)", queries[1]);
    }

    [Fact]
    public async Task Search_WhenCallerCancels_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await CreateProvider(new DelayedHandler()).SearchAsync(["time", "machine"], cancellation.Token));
    }

    [Fact]
    public async Task Search_DoesNotRequireEveryWordOfLongCoverText()
    {
        var handler = new StubHandler(_ => Response(SearchAnswer("a b c d e f g", "h")));

        await CreateProvider(handler).SearchAsync(
            ["a", "b", "c", "d", "e", "f", "g"], TestContext.Current.CancellationToken);

        Assert.Equal(
            "alternative_title:(a OR b OR c OR d OR e OR f OR g) AND author_name:(a OR b OR c OR d OR e OR f OR g)",
            SearchQuery(handler.LastRequestUri!));
    }

    [Fact]
    public async Task Search_AsksOnceForASingleWord()
    {
        var handler = new StubHandler(_ => Response("""{"docs":[]}"""));

        Assert.Empty((await CreateProvider(handler).SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken))!);

        Assert.Equal("simyaci", SearchQuery(handler.LastRequestUri!));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Search_DoesNotAskAgainAfterAFailure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        Assert.Null(await CreateProvider(handler).SearchAsync(
            ["time", "machine"], TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Search_WhenTheWiderQuestionFails_IsNotAnEmptyAnswer()
    {
        int requests = 0;
        var handler = new StubHandler(_ => ++requests == 1
            ? Response("""{"docs":[]}""")
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        Assert.Null(await CreateProvider(handler).SearchAsync(
            ["time", "machlne"], TestContext.Current.CancellationToken));
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task Search_BothQuestionsPassTheGateWithinOneTimeLimit()
    {
        // The second question has to wait longer than the whole search may take.
        using var gate = OpenLibraryRequestGate.ForTests(
            minimumInterval: TimeSpan.FromSeconds(30),
            totalLookupTimeout: TimeSpan.FromMilliseconds(250),
            maximumConcurrentLookups: 1);
        var handler = new StubHandler(_ => Response("""{"docs":[]}"""));

        Assert.Null(await CreateProvider(handler, gate).SearchAsync(
            ["time", "machlne"], TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Search_ReturnsNothingUsableWhenOpenLibraryFails()
    {
        OpenLibraryIsbnMetadataProvider provider = CreateProvider(
            new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        Assert.Null(await provider.SearchAsync(["x"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Search_WhenOpenLibraryIsTooSlow_IsNotAnEmptyAnswer() =>
        Assert.Null(await CreateProvider(new DelayedHandler()).SearchAsync(
            ["x"], TestContext.Current.CancellationToken));

    private static string SearchQuery(Uri uri) =>
        Uri.UnescapeDataString(uri.Query["?q=".Length..uri.Query.IndexOf('&', StringComparison.Ordinal)]);

    private static string SearchAnswer(string title, string author) =>
        $$"""{"docs":[{"title":"{{title}}","author_name":["{{author}}"]}]}""";

    private static OpenLibraryIsbnMetadataProvider CreateProvider(
        HttpMessageHandler handler,
        OpenLibraryRequestGate? requestGate = null)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://openlibrary.org/"),
            Timeout = TimeSpan.FromMilliseconds(250),
        };
        return new OpenLibraryIsbnMetadataProvider(
            client,
            Options.Create(new OpenLibraryOptions { Enabled = true }),
            requestGate ?? OpenLibraryRequestGate.UnthrottledForTests());
    }

    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        internal Uri? LastRequestUri { get; private set; }
        internal string LastUserAgent { get; private set; } = string.Empty;
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastUserAgent = request.Headers.UserAgent.ToString();
            RequestCount++;
            return Task.FromResult(responder(request));
        }
    }

    private sealed class DelayedHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return Response("{}");
        }
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource requestStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int requestCount;

        internal Task RequestStarted => requestStarted.Task;
        internal int RequestCount => Volatile.Read(ref requestCount);

        internal void Release() => release.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref requestCount);
            requestStarted.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return Response("{}");
        }
    }
}
