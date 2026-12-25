using System.Text;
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

    [Fact]
    public async Task Search_KeepsPrintingsAuthorsAndCollectionsApart()
    {
        IntakeBookCandidate first = Book("Simyacı", "Paulo Coelho", isbn: "9789755106823");
        var ranked = new RankedSource(
        [
            first,
            first with { EditionNumber = 1, EditionStatement = "1. baskı" },
            first with { EditionNumber = 155, EditionStatement = "155. baskı" },
            Book("Seçme Şiirler Simyacı", "Orhan Veli"),
            Book("Seçme Şiirler Simyacı", "Edip Cansever"),
        ]);

        BookTextSearchResponse response = await Service(ranked).SearchAsync(
            "Simyacı seçme şiirler", TestContext.Current.CancellationToken);

        // The record without a printing adds nothing to the two that name one.
        Assert.Equal(4, response.Candidates.Count);
        Assert.Equal([1, 155], response.Candidates
            .Where(book => book.Isbn is not null).Select(book => book.EditionNumber).Order());
    }

    [Fact]
    public async Task Search_PrefersThePrintingWhoseTranslatorIsOnTheCover()
    {
        IntakeBookCandidate other = Book("Körlük", "José Saramago") with
        {
            Translators = ["Işık Ergüden"],
            Publisher = "Kırmızı Kedi",
        };
        var ranked = new RankedSource(
            [other, other with { Translators = ["Aykut Derman"], Publisher = "Can" }]);

        BookTextSearchResponse response = await Service(ranked).SearchAsync(
            "SARAMAGO KÖRLÜK TÜRKÇESİ AYKUT DERMAN", TestContext.Current.CancellationToken);

        Assert.Equal(["Aykut Derman"], response.Candidates[0].Translators);
    }

    [Fact]
    public async Task Search_ListsTheAuthorsBooksWhenOnlyTheAuthorIsLegible()
    {
        var ranked = new RankedSource(
        [
            Book("Simyacı", "Paulo Coelho"),
            Book("Portekiz Tarihi", "Başka Biri"),
            Book("Hac", "Paulo Coelho"),
        ]);

        BookTextSearchResponse response = await Service(ranked).SearchAsync(
            "PAuro COELHO", TestContext.Current.CancellationToken);

        Assert.Equal(["Simyacı", "Hac"], response.Candidates.Select(book => book.Title));
    }

    [Fact]
    public async Task Search_AsksAgainWithoutTheScrapsAroundASurname()
    {
        var library = new ExactSource(words => words.Count == 1
            ? [Book("Simyacı", "Paulo Coelho"), Book("Portekiz Tarihi", "Başka Biri")]
            : []);
        var unreachable = new ExactSource(_ => null);

        BookTextSearchResponse response = await Service(library, unreachable).SearchAsync(
            "COELHO 164 can", TestContext.Current.CancellationToken);

        Assert.Equal(["Simyacı"], response.Candidates.Select(book => book.Title));
        Assert.Equal([["COELHO", "164", "can"], ["COELHO"]], library.Requests);
        Assert.Single(unreachable.Requests);
    }

    [Fact]
    public async Task Search_DoesNotRepeatAQuestionThatWouldNotChange()
    {
        var library = new ExactSource(_ => []);

        Assert.Equal("NotFound", (await Service(library).SearchAsync(
            "coelho simyacı", TestContext.Current.CancellationToken)).Status);
        Assert.Single(library.Requests);
    }

    [Fact]
    public async Task Search_FindsASharedBookByTheTitleOthersRecognized()
    {
        var shared = new SharedCatalog("Tutunamayanlar", "Oğuz Atay");
        var service = new BookTextSearchService(
            shared, [new RankedSource([Book("Tutunamayanlar", "Oğuz Atay")])]);

        BookTextSearchResponse response = await service.SearchAsync(
            "Oğuz ATAY\nTUTUNAMAYANLAR", TestContext.Current.CancellationToken);

        Assert.Equal(shared.Id, response.Candidates[0].SharedEditionId);
    }

    [Fact]
    public async Task Search_PutsTheSharedEditionBeforeManyPrintings()
    {
        var shared = new SharedCatalog("Simyacı", "Paulo Coelho");
        var service = new BookTextSearchService(shared, [new RankedSource(
            [.. Enumerable.Range(1, 15).Select(printing => Book("Simyacı", "Paulo Coelho") with
            {
                Publisher = "Can Yayınları",
                EditionNumber = printing,
            })])]);

        BookTextSearchResponse response = await service.SearchAsync(
            "PAULO COELHO SİMYACI CAN YAYINLARI", TestContext.Current.CancellationToken);

        Assert.Equal(shared.Id, response.Candidates[0].SharedEditionId);
        Assert.Equal(BookTextSearchService.MaximumCandidates, response.Candidates.Count);
    }

    [Fact]
    public async Task Search_SurvivesATitleWithMeaninglessCodePoints()
    {
        var service = new BookTextSearchService(
            new SharedCatalog("Simyacı", "Paulo Coelho"),
            [new RankedSource([Book("Simyacı\uFFFE", "Paulo Coelho")])]);

        Assert.Equal("Found", (await service.SearchAsync(
            "simyacı paulo coelho", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Search_KeepsUnnumberedPrintingsOfDifferentYears()
    {
        IntakeBookCandidate old = Book("Simyacı", "Paulo Coelho", isbn: "9789755106823") with
        {
            PublicationYear = 1996,
        };

        Assert.Equal(2, (await Service(new RankedSource([old, old with { PublicationYear = 2021 }]))
            .SearchAsync("simyacı", TestContext.Current.CancellationToken)).Candidates.Count);
    }

    [Fact]
    public async Task Search_DoesNotAskAnUnreachableLibraryTwice()
    {
        var library = new ExactSource(_ => null);

        await Service(new RankedSource([Book("Tutunamayanlar", "Oğuz Atay")]), library).SearchAsync(
            "tutunamayanlar", TestContext.Current.CancellationToken);

        Assert.Single(library.Requests);
    }

    [Fact]
    public async Task Search_SparesTheLastResortWhenABookIsRecognized()
    {
        var last = new LastResort([Book("Tutunamayanlar", "Oğuz Atay")]);

        await Service(new RankedSource([Book("Tutunamayanlar", "Oğuz Atay")]), last).SearchAsync(
            "tutunamayanlar", TestContext.Current.CancellationToken);

        Assert.Empty(last.Requests);
    }

    [Fact]
    public async Task Search_AsksTheLastResortWhenOnlyTheAuthorsNameFits()
    {
        var ranked = new RankedSource([Book("Trading in the Zone", "Mark Douglas")]);
        var last = new LastResort([Book("Nedensellik", "Douglas Kutach", "Union")]);

        BookTextSearchResponse response = await Service(ranked, last).SearchAsync(
            "Douglas Kutach Nedensellik", TestContext.Current.CancellationToken);

        Assert.Equal("Union", Assert.Single(response.Candidates).Provider);
        Assert.Equal(["Douglas", "Kutach", "Nedensellik"], Assert.Single(last.Requests));
    }

    [Fact]
    public async Task Search_AsksTheLastResortWhenATypedAuthorWroteNoneOfTheBooksFound()
    {
        var ranked = new RankedSource([Book("Kelamda Nedensellik", "Osman Demir")]);
        var last = new LastResort([Book("Nedensellik", "Douglas Kutach", "Union")]);

        BookTextSearchResponse response = await Service(ranked, last).SearchAsync(
            "nedensellik kutach", TestContext.Current.CancellationToken);

        Assert.Equal("Union", response.Candidates[0].Provider);
    }

    [Theory]
    [InlineData(true, true, "NotFound")]
    [InlineData(true, false, "Unavailable")]
    [InlineData(false, true, "Unavailable")]
    [InlineData(false, false, "Unavailable")]
    public async Task Search_SaysNobodyKnowsTheBookOnlyWhenEverySourceAnswered(
        bool rankedAnswers,
        bool lastAnswers,
        string status) =>
        Assert.Equal(status, (await Service(
            new RankedSource(rankedAnswers ? [] : null),
            new LastResort(lastAnswers ? [] : null)).SearchAsync(
                "tutunamayanlar", TestContext.Current.CancellationToken)).Status);

    [Fact]
    public async Task Search_NoticesASourceThatFailsOnlyWhenAskedAgain()
    {
        var library = new ExactSource(words => words.Count == 1 ? null : []);

        Assert.Equal("Unavailable", (await Service(library, new LastResort([])).SearchAsync(
            "COELHO 164 can", TestContext.Current.CancellationToken)).Status);
        Assert.Equal(2, library.Requests.Count);
    }

    [Fact]
    public async Task Search_ShowsWhatWasFoundEvenWhenAnotherSourceFailed() =>
        Assert.Equal("Found", (await Service(
            new RankedSource(null),
            new LastResort([Book("Tutunamayanlar", "Oğuz Atay")])).SearchAsync(
                "tutunamayanlar", TestContext.Current.CancellationToken)).Status);

    private static BookTextSearchService Service(params IBookTextSearchSource[] sources) =>
        new(new EmptySharedCatalog(), sources);

    private static IntakeBookCandidate Book(
        string title,
        string author,
        string provider = "OpenLibrary",
        string? isbn = null) =>
        new(isbn, title, null, null, null, null, null, null, null, null, [author], [], "Print", null, provider, null);

    private sealed class RankedSource(IReadOnlyList<IntakeBookCandidate>? books) : IRankedBookTextSearchSource
    {
        public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
            IReadOnlyList<string> words,
            CancellationToken cancellationToken) => Task.FromResult(books);
    }

    private sealed class ExactSource(
        Func<IReadOnlyList<string>, IReadOnlyList<IntakeBookCandidate>?> answer) : IBookTextSearchSource
    {
        internal List<IReadOnlyList<string>> Requests { get; } = [];

        public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
            IReadOnlyList<string> words,
            CancellationToken cancellationToken)
        {
            Requests.Add(words);
            return Task.FromResult(answer(words));
        }
    }

    private sealed class LastResort(IReadOnlyList<IntakeBookCandidate>? books) : ILastResortBookTextSearchSource
    {
        internal List<IReadOnlyList<string>> Requests { get; } = [];

        public Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
            IReadOnlyList<string> words,
            CancellationToken cancellationToken)
        {
            Requests.Add(words);
            return Task.FromResult(books);
        }
    }

    // Like the real one, matches the beginning of a title.
    private sealed class SharedCatalog(string title, string author) : ISharedCatalogEditionSearchReader
    {
        internal Guid Id { get; } = Guid.CreateVersion7();

        public Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
            SharedCatalogEditionSearchQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SharedCatalogEditionSearchItem>>(
                // The database key is made the same way, and just as strict.
                title.StartsWith(query.Value.Normalize(NormalizationForm.FormD).Normalize(), StringComparison.OrdinalIgnoreCase)
                    ? [new(Id, Guid.CreateVersion7(), title, null, null, "Print", [author], [])]
                    : []);
    }

    private sealed class EmptySharedCatalog : ISharedCatalogEditionSearchReader
    {
        public Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
            SharedCatalogEditionSearchQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SharedCatalogEditionSearchItem>>([]);
    }
}
