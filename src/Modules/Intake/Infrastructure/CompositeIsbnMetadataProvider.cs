using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class CompositeIsbnMetadataProvider(
    IEnumerable<IIsbnMetadataSource> sources) : IIsbnMetadataProvider
{
    // Someone is adding a book: a better spelling is worth a short wait only.
    private static readonly TimeSpan SpellingPatience = TimeSpan.FromSeconds(1.5);

    private readonly IIsbnMetadataSource[] sources = [.. sources];

    public async Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        if (sources.Length == 0)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }

        var sawUnavailable = false;
        IGrouping<int, IIsbnMetadataSource>[] tiers = [.. sources
            .OrderBy(source => source.Priority)
            .GroupBy(source => source.Priority)];
        for (int index = 0; index < tiers.Length; index++)
        {
            IsbnMetadataProviderResult result = await LookupTierAsync(
                tiers[index],
                canonicalIsbn,
                cancellationToken);
            if (result is { Status: IsbnMetadataProviderStatus.Found, Candidate: { } candidate })
            {
                return BookSpelling.MayHaveLostLetters(candidate)
                    ? IsbnMetadataProviderResult.Found(await FillSpellingAsync(
                        candidate,
                        tiers[(index + 1)..].SelectMany(tier => tier),
                        canonicalIsbn,
                        cancellationToken))
                    : result;
            }
            sawUnavailable |= result.Status == IsbnMetadataProviderStatus.Unavailable;
        }

        return sawUnavailable
            ? IsbnMetadataProviderResult.Unavailable()
            : IsbnMetadataProviderResult.NotFound();
    }

    // Asks the sources that would not have been asked, for their letters only.
    private static async Task<IsbnMetadataProviderCandidate> FillSpellingAsync(
        IsbnMetadataProviderCandidate candidate,
        IEnumerable<IIsbnMetadataSource> others,
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(SpellingPatience);
        IsbnMetadataProviderResult other = await LookupTierAsync(
            others,
            canonicalIsbn,
            patience.Token,
            cancellationToken);
        return other.Candidate is null ? candidate : BookSpelling.Fill(candidate, other.Candidate);
    }

    private static Task<IsbnMetadataProviderResult> LookupTierAsync(
        IEnumerable<IIsbnMetadataSource> tier,
        string canonicalIsbn,
        CancellationToken cancellationToken) =>
        LookupTierAsync(tier, canonicalIsbn, cancellationToken, cancellationToken);

    private static async Task<IsbnMetadataProviderResult> LookupTierAsync(
        IEnumerable<IIsbnMetadataSource> tier,
        string canonicalIsbn,
        CancellationToken sourceCancellationToken,
        CancellationToken requestCancellationToken)
    {
        using var remaining = CancellationTokenSource.CreateLinkedTokenSource(sourceCancellationToken);
        var pending = tier
            .Select(source => LookupSafelyAsync(source, canonicalIsbn, remaining.Token, requestCancellationToken))
            .ToList();
        var sawUnavailable = false;

        while (pending.Count > 0)
        {
            Task<IsbnMetadataProviderResult> completed = await Task.WhenAny(pending);
            pending.Remove(completed);
            IsbnMetadataProviderResult result = await completed;
            if (result is
                {
                    Status: IsbnMetadataProviderStatus.Found,
                    Candidate: not null,
                } &&
                CatalogIsbnValidator.TryCanonicalize(
                    result.Candidate.Isbn,
                    out string candidateIsbn) &&
                string.Equals(candidateIsbn, canonicalIsbn, StringComparison.Ordinal))
            {
                await CancelAndObserveAsync(remaining, pending);
                return result;
            }
            sawUnavailable |= result.Status is
                IsbnMetadataProviderStatus.Unavailable or IsbnMetadataProviderStatus.Found;
        }

        return sawUnavailable
            ? IsbnMetadataProviderResult.Unavailable()
            : IsbnMetadataProviderResult.NotFound();
    }

    private static async Task<IsbnMetadataProviderResult> LookupSafelyAsync(
        IIsbnMetadataSource source,
        string canonicalIsbn,
        CancellationToken sourceCancellationToken,
        CancellationToken requestCancellationToken)
    {
        try
        {
            return await source.LookupAsync(canonicalIsbn, sourceCancellationToken);
        }
        catch (OperationCanceledException) when (!requestCancellationToken.IsCancellationRequested)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or InvalidDataException)
        {
            return IsbnMetadataProviderResult.Unavailable();
        }
    }

    private static async Task CancelAndObserveAsync(
        CancellationTokenSource cancellation,
        List<Task<IsbnMetadataProviderResult>> pending)
    {
        cancellation.Cancel();
        if (pending.Count > 0)
        {
            await Task.WhenAll(pending);
        }
    }
}
