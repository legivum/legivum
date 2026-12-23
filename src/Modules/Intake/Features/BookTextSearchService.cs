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

internal sealed class BookTextSearchService(
    ISharedCatalogEditionSearchReader sharedCatalog,
    IEnumerable<IBookTextSearchSource> sources)
{
    internal const int MaximumCandidates = 12;
    private const int MaximumExactWords = 6;
    private const double MinimumTitleCoverage = 0.6;

    private readonly IBookTextSearchSource[] exact =
        [.. sources.Where(source => source is not IRankedBookTextSearchSource)];
    private readonly IRankedBookTextSearchSource[] ranked =
        [.. sources.OfType<IRankedBookTextSearchSource>()];

    internal async Task<BookTextSearchResponse> SearchAsync(
        string text,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> words = BookText.SearchWords(text);
        if (words.Count == 0)
        {
            return new BookTextSearchResponse("NotFound", []);
        }
        string[] folded = [.. words.Select(BookText.Fold)];

        IReadOnlyList<IntakeBookCandidate> local = await SearchSharedCatalogAsync(text, cancellationToken);
        Task<IReadOnlyList<IntakeBookCandidate>?[]> rankedSearch = AskAsync(ranked, words, cancellationToken);
        // Exact sources need every word, so long cover text would find nothing.
        Task<IReadOnlyList<IntakeBookCandidate>?[]> exactSearch = words.Count <= MaximumExactWords
            ? AskAsync(exact, words, cancellationToken)
            : Task.FromResult<IReadOnlyList<IntakeBookCandidate>?[]>([]);
        IReadOnlyList<IntakeBookCandidate>?[] rankedAnswers = await rankedSearch;
        IReadOnlyList<IntakeBookCandidate>?[] exactAnswers = await exactSearch;

        IntakeBookCandidate[] found = Order(folded, Found(rankedAnswers));
        if (exactAnswers.All(answer => answer is null or { Count: 0 }) && found.Length > 0)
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

        IntakeBookCandidate[] candidates = Order(
            folded,
            [.. local, .. Found(exactAnswers), .. found]);
        if (candidates.Length > 0)
        {
            return new BookTextSearchResponse("Found", candidates);
        }
        bool answered = rankedAnswers.Concat(exactAnswers).Any(answer => answer is not null);
        return new BookTextSearchResponse(answered ? "NotFound" : "Unavailable", []);
    }

    private async Task<IReadOnlyList<IntakeBookCandidate>> SearchSharedCatalogAsync(
        string text,
        CancellationToken cancellationToken)
    {
        SharedCatalogEditionSearchQuery query;
        try
        {
            query = SharedCatalogEditionSearchQuery.Create(text, limit: 5);
        }
        catch (ArgumentException)
        {
            return [];
        }
        IReadOnlyList<SharedCatalogEditionSearchItem> items =
            await sharedCatalog.SearchAsync(query, cancellationToken);
        return [.. items.Select(item => new IntakeBookCandidate(
            item.Isbn,
            item.Title,
            item.Subtitle,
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
        IReadOnlyList<string> foldedInput,
        IEnumerable<IntakeBookCandidate> candidates) =>
        [.. candidates
            .Select(candidate => (
                Candidate: candidate,
                Title: BookText.Coverage(foldedInput, candidate.Title),
                Author: BookText.Coverage(foldedInput, string.Join(' ', candidate.Authors.Take(2))),
                Used: BookText.Words(candidate.Title).Select(BookText.Fold)
                    .Count(word => foldedInput.Any(input => BookText.Similar(input, word)))))
            .Where(match => match.Title >= MinimumTitleCoverage)
            .OrderByDescending(match => Math.Round((match.Title * 2) + match.Author, 1))
            .ThenByDescending(match => match.Used)
            .Select(match => match.Candidate)
            .DistinctBy(candidate => IsbnKey(candidate.Isbn) ?? string.Join(
                '\n',
                BookText.Fold(candidate.Title),
                BookText.Fold(candidate.Publisher ?? string.Empty),
                candidate.PublicationYear))
            .Take(MaximumCandidates)];

    // Older records carry the ten-digit form of the same number.
    private static string? IsbnKey(string? isbn) =>
        isbn is { Length: 13 } ? isbn[3..12] : isbn is { Length: 10 } ? isbn[..9] : isbn;
}
