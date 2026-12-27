using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class LibraryBookMetadataService(
    LegivumDbContext database,
    ICatalogLocalMetadataStore catalogStore)
{
    internal async Task<LibraryBookMetadataResult> GetAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty ||
            libraryId == Guid.Empty ||
            catalogEntryId == Guid.Empty)
        {
            return LibraryBookMetadataResult.NotFound;
        }

        LibraryRole? role = await ReadRoleAsync(accountId, libraryId, cancellationToken);
        if (role is null)
        {
            return LibraryBookMetadataResult.NotFound;
        }
        if (!LibraryBookAccessPolicy.CanList(role.Value))
        {
            return LibraryBookMetadataResult.Forbidden;
        }

        CatalogLocalMetadata? metadata = await catalogStore.ReadAsync(
            new CatalogLocalMetadataQuery(
                libraryId,
                new CatalogLibraryEditionId(catalogEntryId)),
            cancellationToken);
        return metadata is null
            ? LibraryBookMetadataResult.NotFound
            : LibraryBookMetadataResult.Found(ToResponse(metadata));
    }

    internal async Task<LibraryBookMetadataResult> UpdateAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        UpdateBookMetadataRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (accountId == Guid.Empty ||
            libraryId == Guid.Empty ||
            catalogEntryId == Guid.Empty ||
            request.ExpectedRevision <= 0)
        {
            return LibraryBookMetadataResult.Invalid;
        }

        LibraryRole? role = await ReadRoleAsync(accountId, libraryId, cancellationToken);
        if (role is null)
        {
            return LibraryBookMetadataResult.NotFound;
        }
        if (!LibraryBookAccessPolicy.CanAdd(role.Value))
        {
            return LibraryBookMetadataResult.Forbidden;
        }

        var query = new CatalogLocalMetadataQuery(
            libraryId,
            new CatalogLibraryEditionId(catalogEntryId));
        CatalogLocalMetadata? current = await catalogStore.ReadAsync(query, cancellationToken);
        if (current is null)
        {
            return LibraryBookMetadataResult.NotFound;
        }

        ManualCatalogDraft draft;
        try
        {
            draft = ManualCatalogDraft.Create(
                libraryId,
                request.Title,
                request.TitleLanguage,
                request.OriginalTitle,
                request.OriginalTitleLanguage,
                request.Subtitle,
                request.EditionLanguage,
                request.Publisher,
                request.PublicationPlace,
                request.PublicationYear,
                request.EditionNumber,
                request.EditionStatement,
                request.Isbn,
                request.PageCount,
                request.DurationSeconds,
                request.Authors,
                request.Translators,
                current.Format,
                CatalogSeriesAndSize.Create(
                    request.SeriesTitle,
                    request.SeriesNumber,
                    request.HeightMillimetres));
        }
        catch (ArgumentException)
        {
            return LibraryBookMetadataResult.Invalid;
        }

        CatalogLocalMetadataUpdateResult update = await catalogStore.UpdateAsync(
            new CatalogLocalMetadataUpdate(
                new CatalogLibraryEditionId(catalogEntryId),
                request.ExpectedRevision,
                draft),
            cancellationToken);
        if (update.Status == CatalogLocalMetadataUpdateStatus.RevisionConflict ||
            update.Status == CatalogLocalMetadataUpdateStatus.FormatConflict)
        {
            return LibraryBookMetadataResult.RevisionConflict;
        }
        if (update.Status == CatalogLocalMetadataUpdateStatus.NotFound)
        {
            return LibraryBookMetadataResult.NotFound;
        }
        if (update.Status != CatalogLocalMetadataUpdateStatus.Updated)
        {
            throw new InvalidOperationException("The catalog metadata update result is invalid.");
        }

        CatalogLocalMetadata updated = update.Metadata
            ?? throw new InvalidOperationException("The catalog update did not return metadata.");
        return LibraryBookMetadataResult.Updated(ToResponse(updated));
    }

    private Task<LibraryRole?> ReadRoleAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);

    internal static BookMetadataResponse ToResponse(CatalogLocalMetadata metadata) =>
        new(
            metadata.CatalogEntryId.Value,
            metadata.EditionId.Value,
            metadata.WorkId.Value,
            metadata.Revision,
            metadata.Title,
            metadata.TitleLanguage,
            metadata.OriginalTitle,
            metadata.OriginalTitleLanguage,
            metadata.Subtitle,
            metadata.EditionLanguage,
            metadata.Publisher,
            metadata.PublicationPlace,
            metadata.PublicationYear,
            metadata.EditionNumber,
            metadata.EditionStatement,
            metadata.Isbn,
            metadata.PageCount,
            metadata.DurationSeconds,
            metadata.Authors,
            metadata.Translators,
            metadata.Format.ToString(),
            metadata.SeriesAndSize.SeriesTitle,
            metadata.SeriesAndSize.SeriesNumber,
            metadata.SeriesAndSize.HeightMillimetres);
}

internal sealed record LibraryBookMetadataResult(
    LibraryBookMetadataStatus Status,
    BookMetadataResponse? Metadata)
{
    internal static LibraryBookMetadataResult Invalid { get; } =
        new(LibraryBookMetadataStatus.Invalid, null);

    internal static LibraryBookMetadataResult NotFound { get; } =
        new(LibraryBookMetadataStatus.NotFound, null);

    internal static LibraryBookMetadataResult Forbidden { get; } =
        new(LibraryBookMetadataStatus.Forbidden, null);

    internal static LibraryBookMetadataResult RevisionConflict { get; } =
        new(LibraryBookMetadataStatus.RevisionConflict, null);

    internal static LibraryBookMetadataResult Found(BookMetadataResponse metadata) =>
        new(LibraryBookMetadataStatus.Found, metadata);

    internal static LibraryBookMetadataResult Updated(BookMetadataResponse metadata) =>
        new(LibraryBookMetadataStatus.Updated, metadata);
}

internal enum LibraryBookMetadataStatus
{
    Found,
    Updated,
    Invalid,
    NotFound,
    Forbidden,
    RevisionConflict,
}
