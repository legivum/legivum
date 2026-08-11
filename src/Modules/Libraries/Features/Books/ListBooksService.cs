using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class ListBooksService
{
    public static Task<IReadOnlyList<BookDraftProjection>> ListBooksAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        // Role-aware orchestration boundary for listing
        return Task.FromResult<IReadOnlyList<BookDraftProjection>>([]);
    }
}
