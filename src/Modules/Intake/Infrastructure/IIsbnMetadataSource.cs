using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Infrastructure;

internal interface IIsbnMetadataSource
{
    int Priority => 0;

    Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken);
}
