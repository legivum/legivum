using System.Globalization;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Features;

// Finds the books a piece of cover text may belong to.
internal interface IBookTextSearchSource
{
    /// <summary>`null` when the source could not be asked.</summary>
    Task<IReadOnlyList<IntakeBookCandidate>?> SearchAsync(
        IReadOnlyList<string> words,
        CancellationToken cancellationToken);
}

// Ranks by relevance and tolerates words it does not know.
internal interface IRankedBookTextSearchSource : IBookTextSearchSource;

// Asked only for books the other sources do not recognize, to spare its operator.
// Needs every word, like a library.
internal interface ILastResortBookTextSearchSource : IBookTextSearchSource;

internal sealed class BookTextSearchService(
    ISharedCatalogEditionSearchReader sharedCatalog,
    IEnumerable<IBookTextSearchSource> sources)
{
    internal const int MaximumCandidates = 12;
    private const int MaximumExactWords = 6;
    private const int MaximumSharedQueries = 4;
    internal const double MinimumTitleCoverage = 0.6;
    private const double MinimumAuthorCoverage = 0.8;

    private readonly IBookTextSearchSource[] exact =
        [.. sources.Where(source =>
            source is not (IRankedBookTextSearchSource or ILastResortBookTextSearchSource))];
    private readonly IRankedBookTextSearchSource[] ranked =
        [.. sources.OfType<IRankedBookTextSearchSource>()];
    private readonly ILastResortBookTextSearchSource[] lastResort =
        [.. sources.OfType<ILastResortBookTextSearchSource>()];

    internal async Task<BookTextSearchResponse> SearchAsync(
        string text,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> words = BookText.SearchWords(text);
        if (words.Count == 0)
        {
            return new BookTextSearchResponse("NotFound", []);
        }
        IReadOnlyList<string> seen = BookText.ComparedWords(text);

        Task<IReadOnlyList<IntakeBookCandidate>?[]> rankedSearch = AskAsync(ranked, words, cancellationToken);
        // Exact sources need every word, so long cover text would find nothing.
        Task<IReadOnlyList<IntakeBookCandidate>?[]> exactSearch = words.Count <= MaximumExactWords
            ? AskAsync(exact, words, cancellationToken)
            : Task.FromResult<IReadOnlyList<IntakeBookCandidate>?[]>([]);
        IReadOnlyList<IntakeBookCandidate>?[] rankedAnswers = await rankedSearch;
        IReadOnlyList<IntakeBookCandidate>?[] exactAnswers = await exactSearch;

        IntakeBookCandidate[] found = Order(seen, Found(rankedAnswers));
        // An empty array: not asked yet. A source that failed is not asked again.
        if (exactAnswers.All(answer => answer is { Count: 0 }) && found.Length > 0)
        {
            // The best guess spells the title and author correctly: ask again.
            // Libraries write first names differently, so the last one decides.
            string? author = found[0].Authors is [string first, ..] ? first.Split(' ')[^1] : null;
            IReadOnlyList<string> corrected = BookText.SearchWords($"{found[0].Title} {author}");
            if (corrected.Count > 0)
            {
                exactAnswers = await AskAsync(
                    exact,
                    [.. corrected.Take(MaximumExactWords)],
                    cancellationToken);
            }
        }

        found = Order(seen, [.. Found(exactAnswers), .. found]);
        IReadOnlyList<IntakeBookCandidate>?[][] again = [];
        if (found.Length == 0 && ClearWords(words) is { Length: > 0 } clear)
        {
            // A decorated title is often lost and leaves scraps beside the
            // author's name: "COELHO 164 can". Ask once more without them.
            again = await Task.WhenAll(
                AskAsync(Answering(ranked, rankedAnswers), clear, cancellationToken),
                AskAsync(
                    Answering(exact, exactAnswers),
                    [.. clear.Take(MaximumExactWords)],
                    cancellationToken));
            found = Order(seen, again.SelectMany(Found));
        }
        IReadOnlyList<IntakeBookCandidate>?[] lastAnswers = [];
        if (!IsRecognized(words, seen, found))
        {
            string[] fewer = ClearWords(words);
            lastAnswers = await AskAsync(
                lastResort,
                fewer.Length > 0 ? fewer : words,
                cancellationToken);
            found = Order(seen, [.. Found(lastAnswers), .. found]);
        }
        found = BookSpelling.Share(found);
        IReadOnlyList<IntakeBookCandidate> local = await SearchSharedCatalogAsync(
            text,
            found,
            cancellationToken);
        IntakeBookCandidate[] candidates =
            [.. WithoutRepeats(Order(seen, [.. local, .. found])).Take(MaximumCandidates)];
        if (candidates.Length > 0)
        {
            return new BookTextSearchResponse("Found", candidates);
        }
        // One silent source is enough: it may be the one that knows the book.
        bool complete = again.Append(rankedAnswers).Append(exactAnswers).Append(lastAnswers)
            .All(answers => answers.All(answer => answer is not null));
        return new BookTextSearchResponse(complete ? "NotFound" : "Unavailable", []);
    }

    // Long cover text always holds words that belong to no book. Someone who
    // typed a few words means every one of them, so another author's book of the
    // same title is not the one.
    private static bool IsRecognized(
        IReadOnlyList<string> words,
        IReadOnlyList<string> seen,
        IReadOnlyList<IntakeBookCandidate> found) =>
        found.Any(candidate => Match.Of(seen, candidate).IsPlausible &&
            (words.Count > MaximumExactWords || Explains(candidate, seen)));

    private static bool Explains(IntakeBookCandidate candidate, IReadOnlyList<string> seen)
    {
        IReadOnlyList<string> known = BookText.ComparedWords(string.Join(
            ' ',
            [candidate.Title, candidate.Subtitle, candidate.Publisher, .. candidate.Authors, .. candidate.Translators]));
        return seen.All(word => known.Any(other => BookText.Similar(word, other)));
    }

    // Empty when leaving out the scraps would change nothing.
    private static string[] ClearWords(IReadOnlyList<string> words)
    {
        string[] clear = [.. words.Where(word => word.Length >= 4 && word.All(char.IsLetter))];
        return clear.Length < words.Count ? clear : [];
    }

    // Sources that failed are left alone; those not asked yet are included.
    private static IEnumerable<IBookTextSearchSource> Answering(
        IReadOnlyList<IBookTextSearchSource> asked,
        IReadOnlyList<IntakeBookCandidate>?[] answers) =>
        asked.Where((_, index) => index >= answers.Length || answers[index] is not null);

    // The shared catalog matches the beginning of a title, so it is asked for
    // the text itself and for the titles the other sources recognized in it.
    private async Task<IReadOnlyList<IntakeBookCandidate>> SearchSharedCatalogAsync(
        string text,
        IReadOnlyList<IntakeBookCandidate> found,
        CancellationToken cancellationToken)
    {
        IEnumerable<string> titles = found
            .Select(candidate => candidate.Title)
            .Prepend(string.Join(' ', BookText.Words(text)))
            .DistinctBy(BookText.Fold, StringComparer.Ordinal)
            .Take(MaximumSharedQueries);
        var items = new List<SharedCatalogEditionSearchItem>();
        foreach (string title in titles)
        {
            if (SharedQuery(title) is SharedCatalogEditionSearchQuery query)
            {
                items.AddRange(await sharedCatalog.SearchAsync(query, cancellationToken));
            }
        }
        return [.. items.DistinctBy(item => item.SharedEditionId).Select(item => new IntakeBookCandidate(
            item.Isbn,
            item.Title,
            item.Subtitle,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            item.Authors,
            item.Translators,
            item.Format,
            item.SharedEditionId,
            "LocalCatalog",
            null))];
    }

    private static SharedCatalogEditionSearchQuery? SharedQuery(string title)
    {
        try
        {
            return SharedCatalogEditionSearchQuery.Create(BookText.Normalize(title), limit: 5);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<IntakeBookCandidate>?[]> AskAsync(
        IEnumerable<IBookTextSearchSource> sources,
        IReadOnlyList<string> words,
        CancellationToken cancellationToken) =>
        await Task.WhenAll(sources.Select(source => source.SearchAsync(words, cancellationToken)));

    private static IEnumerable<IntakeBookCandidate> Found(
        IEnumerable<IReadOnlyList<IntakeBookCandidate>?> answers) =>
        answers.SelectMany(answer => answer ?? []);

    // Best match first; equal matches keep the order of their sources.
    private static IntakeBookCandidate[] Order(
        IReadOnlyList<string> seen,
        IEnumerable<IntakeBookCandidate> candidates)
    {
        (IntakeBookCandidate Candidate, Match Match)[] matches = [.. candidates
            .Select(candidate => (candidate, Match.Of(seen, candidate)))];
        // Only the author may be legible, or typed: then any of their books.
        bool titleSeen = matches.Any(item => item.Match.IsPlausible);
        return [.. matches
            .Where(item => titleSeen ? item.Match.IsPlausible : item.Match.IsByAuthor)
            .OrderByDescending(item => item.Match.Score)
            // Already in the instance's own catalog: using it avoids a duplicate.
            .ThenByDescending(item => item.Candidate.SharedEditionId is not null)
            .ThenByDescending(item => item.Match.PrintingScore)
            .ThenByDescending(item => item.Match.TitleWords)
            .Select(item => item.Candidate)];
    }

    // One number may cover many printings. A record that names its printing, or
    // is in the shared catalog, makes one with the same number that does not
    // superfluous.
    private static IEnumerable<IntakeBookCandidate> WithoutRepeats(
        IReadOnlyList<IntakeBookCandidate> candidates)
    {
        HashSet<string> betterKnown = [.. candidates
            .Where(candidate => candidate.Isbn is not null &&
                (candidate.SharedEditionId is not null || Printing(candidate).Length > 0))
            .Select(candidate => BookIsbn.Key(candidate.Isbn!))];
        return candidates
            .Where(candidate => candidate.SharedEditionId is not null ||
                candidate.Isbn is null ||
                Printing(candidate).Length > 0 ||
                !betterKnown.Contains(BookIsbn.Key(candidate.Isbn)))
            .DistinctBy(candidate => candidate switch
            {
                { SharedEditionId: Guid shared } => shared.ToString(),
                { Isbn: string isbn } => string.Join(
                    '\n',
                    BookIsbn.Key(isbn),
                    Printing(candidate) is { Length: > 0 } printing
                        ? printing
                        : candidate.PublicationYear),
                _ => string.Join(
                    '\n',
                    BookText.Fold(candidate.Title),
                    BookText.Fold(string.Join(' ', candidate.Authors)),
                    BookText.Fold(candidate.Publisher ?? string.Empty),
                    candidate.PublicationYear,
                    Printing(candidate)),
            });
    }

    private static string Printing(IntakeBookCandidate candidate) =>
        candidate.EditionNumber?.ToString(CultureInfo.InvariantCulture) ??
        BookText.Fold(candidate.EditionStatement ?? string.Empty);

    private readonly record struct Match(
        bool IsPlausible,
        bool IsByAuthor,
        double Score,
        double PrintingScore,
        int TitleWords)
    {
        internal static Match Of(IReadOnlyList<string> seen, IntakeBookCandidate candidate)
        {
            double title = BookText.Coverage(seen, candidate.Title);
            double author = BookText.Coverage(seen, string.Join(' ', candidate.Authors.Take(2)));
            // Covers name these too, which tells printings of one book apart.
            double translator = BookText.Coverage(seen, string.Join(' ', candidate.Translators.Take(1)));
            double publisher = BookText.Coverage(seen, candidate.Publisher ?? string.Empty);
            return new Match(
                title >= MinimumTitleCoverage,
                author >= MinimumAuthorCoverage || candidate.Authors.Take(2).Any(name => IsSurnameSeen(seen, name)),
                Math.Round((title * 2) + author, 1),
                Math.Round((translator * 1.5) + publisher, 2),
                BookText.ComparedWords(candidate.Title)
                    .Count(word => seen.Any(input => BookText.Similar(input, word))));
        }

        // Covers set the surname larger, and readers type it alone.
        private static bool IsSurnameSeen(IReadOnlyList<string> seen, string name) =>
            BookText.Words(name) is [.., string surname] &&
            surname.Length >= 4 &&
            seen.Contains(BookText.Fold(surname));
    }
}
