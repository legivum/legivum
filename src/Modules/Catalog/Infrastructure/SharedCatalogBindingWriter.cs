using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class SharedCatalogBindingWriter(
    LegivumDbContext database,
    TimeProvider timeProvider) : ISharedCatalogBindingWriter
{
    public async Task<SharedCatalogBindingReference?> StageAsync(
        SharedCatalogBindingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TargetLibraryId == Guid.Empty || request.SharedEditionId.Value == Guid.Empty)
        {
            throw new ArgumentException("Shared catalog binding source is invalid.", nameof(request));
        }

        Edition? sharedEdition = await database.Set<Edition>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                value => value.Id == request.SharedEditionId.Value &&
                         value.Scope == CatalogScope.Shared &&
                         value.ScopeKey == Guid.Empty,
                cancellationToken);
        if (sharedEdition is null)
        {
            return null;
        }

        LibraryEditionBinding? existing = await database.Set<LibraryEditionBinding>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                value => value.LibraryId == request.TargetLibraryId &&
                         value.EditionId == sharedEdition.Id,
                cancellationToken);
        if (existing is not null)
        {
            return Reference(existing, wasStaged: false);
        }

        LibraryEditionBinding binding = LibraryEditionBinding.Create(
            request.TargetLibraryId,
            sharedEdition,
            timeProvider.GetUtcNow());
        database.Add(binding);
        return Reference(binding, wasStaged: true);
    }

    private static SharedCatalogBindingReference Reference(
        LibraryEditionBinding binding,
        bool wasStaged) =>
        new(
            new CatalogLibraryEditionId(binding.Id),
            binding.EditionFormat switch
            {
                "Print" => CatalogEditionFormat.Print,
                "EBook" => CatalogEditionFormat.EBook,
                "Audiobook" => CatalogEditionFormat.Audiobook,
                _ => throw new InvalidOperationException("Catalog edition format is invalid."),
            },
            wasStaged);
}
