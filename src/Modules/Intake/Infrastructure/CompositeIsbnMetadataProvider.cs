using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class CompositeIsbnMetadataProvider(
    IEnumerable<IIsbnMetadataSource> sources) : IIsbnMetadataProvider
{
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
        foreach (IGrouping<int, IIsbnMetadataSource> tier in sources
            .OrderBy(source => source.Priority)
            .GroupBy(source => source.Priority))
        {
            IsbnMetadataProviderResult result = await LookupTierAsync(
                tier,
                canonicalIsbn,
                cancellationToken);
            if (result.Status == IsbnMetadataProviderStatus.Found)
            {
                return result;
            }
            sawUnavailable |= result.Status == IsbnMetadataProviderStatus.Unavailable;
        }

        return sawUnavailable
            ? IsbnMetadataProviderResult.Unavailable()
            : IsbnMetadataProviderResult.NotFound();
    }

    private static async Task<IsbnMetadataProviderResult> LookupTierAsync(
        IEnumerable<IIsbnMetadataSource> tier,
        string canonicalIsbn,
        CancellationToken cancellationToken)
    {
        using var remaining = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = tier
            .Select(source => LookupSafelyAsync(source, canonicalIsbn, remaining.Token, cancellationToken))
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
