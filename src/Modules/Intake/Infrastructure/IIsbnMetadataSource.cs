using Legivum.Modules.Intake.Contracts;

namespace Legivum.Modules.Intake.Infrastructure;

internal interface IIsbnMetadataSource
{
    Task<IsbnMetadataProviderResult> LookupAsync(
        string canonicalIsbn,
        CancellationToken cancellationToken);
}
