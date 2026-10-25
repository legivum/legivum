using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogBindingReader(LegivumDbContext database) : ICatalogBindingReader
{
    public Task<bool> ExistsAsync(Guid libraryId, Guid catalogEntryId, CancellationToken cancellationToken) =>
        database.Set<LibraryEditionBinding>().AsNoTracking()
            .AnyAsync(binding => binding.LibraryId == libraryId && binding.Id == catalogEntryId, cancellationToken);
}
