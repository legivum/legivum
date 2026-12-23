using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class BookTextSearchServiceTests
{
    [Fact]
    public async Task Search_AsksTheLibraryAgainWithTheCorrectedTitle()
    {
        var ranked = new RankedSource([Book("Kürk Mantolu Madonna", "Sabahattin Ali", "OpenLibrary")]);
        var library = new ExactSource(words => words.Contains("Madonna")
            ? [Book("Kürk mantolu Madonna", "Sabahattin Ali", "Library", isbn: "9789753638029")]
            : []);

        BookTextSearchResponse response = await Service(ranked, library).SearchAsync(
            "KÜRK MANTOLU MODONNA SABAHATTİN ALİ",
            TestContext.Current.CancellationToken);

        Assert.Equal("Found", response.Status);
        Assert.Equal("Library", response.Candidates[0].Provider);
        Assert.Equal(2, library.Requests.Count);
        Assert.Equal(["Kürk", "Mantolu", "Madonna", "Ali"], library.Requests[1]);
    }

    [Fact]
    public async Task Search_PutsTheBookAheadOfBooksAboutIt()
    {
        var ranked = new RankedSource(
        [
            Book("The Transcultural Critic", "Sabahattin Ali"),
            Book("Tutunamayanlar Üzerine İncelemeler ve Yazılar", "Başka Biri"),
            Book("Tutunamayanlar", "Oğuz Atay"),
        ]);

        BookTextSearchResponse response = await Service(ranked).SearchAsync(
            "Oğuz Atay Tutunamayanlar",
            TestContext.Current.CancellationToken);

        Assert.Equal("Oğuz Atay", response.Candidates[0].Authors[0]);
        Assert.DoesNotContain(response.Candidates, book => book.Title.StartsWith("The ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_ShowsOnePrintingOnceWhicheverIsbnFormARecordUses()
    {
        var ranked = new RankedSource(
        [
            Book("Tutunamayanlar", "Oğuz Atay", isbn: "9789754700114"),
            Book("Tutunamayanlar", "Oğuz Atay", isbn: "9754700117"),
        ]);

        Assert.Single((await Service(ranked).SearchAsync(
            "tutunamayanlar",
            TestContext.Current.CancellationToken)).Candidates);
    }

    [Fact]
    public async Task Search_TellsAnUnreachableSourceFromAnUnknownBook()
    {
        Assert.Equal("Unavailable", (await Service(new RankedSource(null)).SearchAsync(
            "tutunamayanlar", TestContext.Current.CancellationToken)).Status);
        Assert.Equal("NotFound", (await Service(new RankedSource([])).SearchAsync(
            "tutunamayanlar", TestContext.Current.CancellationToken)).Status);
        Assert.Equal("NotFound", (await Service(new RankedSource(null)).SearchAsync(
            "— …", TestContext.Current.CancellationToken)).Status);
    }

    private static BookTextSearchService Service(params IBookTextSearchSource[] sources) =>
        new(new EmptySharedCatalog(), sources);

    private static IntakeBookCandidate Book(
        string title,
        string author,
        string provider = "OpenLibrary",
        string? isbn = null) =>
        new(isbn, title, null, null, null, null, null, null, null, [author], [], "Print", null, provider, null);

    private sealed class RankedSource(IReadOnlyList<IntakeBookCandidate>? books) : IRankedBookTextSearchSource
    {
        public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
            IReadOnlyList<string> words,
            CancellationToken cancellationToken) => Task.FromResult(books);
    }

    private sealed class ExactSource(
        Func<IReadOnlyList<string>, IReadOnlyList<IntakeBookCandidate>> answer) : IBookTextSearchSource
    {
        internal List<IReadOnlyList<string>> Requests { get; } = [];

        public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
            IReadOnlyList<string> words,
            CancellationToken cancellationToken)
        {
            Requests.Add(words);
            return Task.FromResult<IReadOnlyList<IntakeBookCandidate>?>(answer(words));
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
