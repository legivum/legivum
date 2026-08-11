using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Catalog.Contracts;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class AddBookService(ICatalogDraftWriter catalogWriter)
{
    public async Task<BookDraftProjection> AddBookAsync(
        AuthenticatedRequestActor actor,
        AddBookDraftRequest request,
        CancellationToken cancellationToken)
    {
        // Role-aware orchestration boundary
        return await catalogWriter.WriteDraftAsync(request, cancellationToken);
    }
}
