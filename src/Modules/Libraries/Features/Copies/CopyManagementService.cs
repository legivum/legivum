using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Copies;

internal sealed class CopyManagementService(
    LegivumDbContext database,
    ICatalogBookProjectionReader catalogReader,
    ICatalogLocalMetadataStore metadataStore,
    ILibraryBookLookReader bookLooks,
    TimeProvider timeProvider)
{
    internal async Task<CopyManagementResult> GetAsync(
        Guid accountId,
        Guid libraryId,
        Guid copyId,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await ReadRoleAsync(accountId, libraryId, cancellationToken);
        if (role is null)
        {
            return CopyManagementResult.NotFound;
        }

        Copy? copy = await database.Set<Copy>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.Id == copyId &&
                    candidate.LibraryId == libraryId,
                cancellationToken);
        return copy is null
            ? CopyManagementResult.NotFound
            : CopyManagementResult.Found(
                await ToResponseAsync(
                    copy,
                    LibraryBookAccessPolicy.CanAdd(role.Value),
                    cancellationToken));
    }

    internal async Task<CopyManagementResult> UpdateAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid copyId,
        UpdateCopyRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedRevision < 1 || request.LocationId == Guid.Empty)
        {
            return CopyManagementResult.Invalid;
        }

        CopyManagementResult? denied = await AuthorizeMutationAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        Copy? copy = await FindTrackedAsync(libraryId, copyId, cancellationToken);
        if (copy is null)
        {
            return CopyManagementResult.NotFound;
        }
        if (copy.Revision != request.ExpectedRevision)
        {
            return CopyManagementResult.RevisionConflict;
        }
        if (request.LocationId is Guid locationId &&
            !await database.Set<Location>().AsNoTracking().AnyAsync(
                location =>
                    location.Id == locationId &&
                    location.LibraryId == libraryId,
                cancellationToken))
        {
            return CopyManagementResult.LocationNotFound;
        }

        Guid? previousLocationId = copy.LocationId;
        try
        {
            bool locationChanged = copy.UpdateDetails(
                request.LocationId,
                CopyDetails.Create(
                    request.Binding ?? copy.Binding?.ToString(),
                    request.Condition,
                    request.AcquiredOn,
                    request.AcquisitionSource,
                    request.Note),
                request.HideFromPublic ?? copy.HideFromPublic,
                timeProvider.GetUtcNow());
            if (locationChanged)
            {
                database.Add(CopyLocationHistory.Create(
                    copy.Id,
                    copy.LibraryId,
                    previousLocationId,
                    copy.LocationId,
                    actor.AccountId,
                    copy.Revision,
                    copy.UpdatedAt));
            }
        }
        catch (ArgumentException)
        {
            return CopyManagementResult.Invalid;
        }
        catch (InvalidOperationException)
        {
            return CopyManagementResult.StateConflict;
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return CopyManagementResult.RevisionConflict;
        }
        return CopyManagementResult.Updated(
            await ToResponseAsync(copy, canEdit: true, cancellationToken));
    }

    internal Task<CopyManagementResult> ArchiveAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid copyId,
        long expectedRevision,
        CancellationToken cancellationToken) =>
        ChangeStateAsync(
            actor,
            libraryId,
            copyId,
            expectedRevision,
            archive: true,
            cancellationToken);

    internal Task<CopyManagementResult> RestoreAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid copyId,
        long expectedRevision,
        CancellationToken cancellationToken) =>
        ChangeStateAsync(
            actor,
            libraryId,
            copyId,
            expectedRevision,
            archive: false,
            cancellationToken);

    private async Task<CopyManagementResult> ChangeStateAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid copyId,
        long expectedRevision,
        bool archive,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (expectedRevision < 1)
        {
            return CopyManagementResult.Invalid;
        }

        CopyManagementResult? denied = await AuthorizeMutationAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (denied is not null)
        {
            return denied;
        }
        Copy? copy = await FindTrackedAsync(libraryId, copyId, cancellationToken);
        if (copy is null)
        {
            return CopyManagementResult.NotFound;
        }
        if (copy.Revision != expectedRevision)
        {
            return CopyManagementResult.RevisionConflict;
        }

        try
        {
            if (archive)
            {
                copy.Archive(actor.AccountId, timeProvider.GetUtcNow());
            }
            else
            {
                copy.Restore(timeProvider.GetUtcNow());
            }
        }
        catch (InvalidOperationException)
        {
            return CopyManagementResult.StateConflict;
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return CopyManagementResult.RevisionConflict;
        }
        return CopyManagementResult.Updated(
            await ToResponseAsync(copy, canEdit: true, cancellationToken));
    }

    private async Task<CopyManagementResult?> AuthorizeMutationAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        CopyAccessStatus access = await ReadAccessAsync(
            accountId,
            libraryId,
            requireEdit: true,
            cancellationToken);
        return access switch
        {
            CopyAccessStatus.NotFound => CopyManagementResult.NotFound,
            CopyAccessStatus.Forbidden => CopyManagementResult.Forbidden,
            _ => null,
        };
    }

    private async Task<CopyAccessStatus> ReadAccessAsync(
        Guid accountId,
        Guid libraryId,
        bool requireEdit,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await ReadRoleAsync(accountId, libraryId, cancellationToken);
        if (role is null)
        {
            return CopyAccessStatus.NotFound;
        }
        if (requireEdit && !LibraryBookAccessPolicy.CanAdd(role.Value))
        {
            return CopyAccessStatus.Forbidden;
        }
        return CopyAccessStatus.Allowed;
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

    private Task<Copy?> FindTrackedAsync(
        Guid libraryId,
        Guid copyId,
        CancellationToken cancellationToken) =>
        database.Set<Copy>().SingleOrDefaultAsync(
            copy => copy.Id == copyId && copy.LibraryId == libraryId,
            cancellationToken);

    private async Task<CopyDetailResponse> ToResponseAsync(
        Copy copy,
        bool canEdit,
        CancellationToken cancellationToken)
    {
        CopyLocationResponse? location = copy.LocationId is Guid locationId
            ? await database.Set<Location>()
                .AsNoTracking()
                .Where(candidate =>
                    candidate.Id == locationId &&
                    candidate.LibraryId == copy.LibraryId)
                .Select(candidate => new CopyLocationResponse(
                    candidate.Id,
                    candidate.Name,
                    candidate.Type,
                    candidate.Depth))
                .SingleAsync(cancellationToken)
            : null;
        IReadOnlyList<CatalogBookProjection> projections = await catalogReader.ReadAsync(
            new CatalogProjectionQuery(
                [new CatalogLibraryEditionId(copy.CatalogEntryId)]),
            cancellationToken);
        CatalogBookProjection catalog = projections.Single();
        CatalogLocalMetadata? edition = await metadataStore.ReadAsync(
            new CatalogLocalMetadataQuery(
                copy.LibraryId,
                new CatalogLibraryEditionId(copy.CatalogEntryId)),
            cancellationToken);
        return new CopyDetailResponse(
            copy.Id,
            copy.LibraryId,
            copy.CatalogEntryId,
            catalog.PrintedTitle,
            catalog.Subtitle,
            catalog.Isbn,
            copy.CatalogFormat,
            copy.Medium.ToString(),
            copy.State.ToString(),
            location,
            copy.Binding?.ToString(),
            copy.Condition,
            copy.AcquiredOn,
            copy.AcquisitionSource,
            copy.Note,
            copy.HideFromPublic,
            canEdit,
            copy.Revision,
            copy.CreatedAt,
            copy.UpdatedAt,
            catalog.Authors,
            catalog.Translators,
            (await bookLooks.ReadAsync(
                [new LibraryBookKey(copy.LibraryId, copy.CatalogEntryId)],
                cancellationToken)).GetValueOrDefault(
                    new LibraryBookKey(copy.LibraryId, copy.CatalogEntryId))?.CoverDesign,
            edition is null ? null : LibraryBookMetadataService.ToResponse(edition));
    }
}

internal sealed record CopyManagementResult(
    CopyManagementStatus Status,
    CopyDetailResponse? Copy)
{
    internal static CopyManagementResult Invalid { get; } =
        new(CopyManagementStatus.Invalid, null);
    internal static CopyManagementResult NotFound { get; } =
        new(CopyManagementStatus.NotFound, null);
    internal static CopyManagementResult Forbidden { get; } =
        new(CopyManagementStatus.Forbidden, null);
    internal static CopyManagementResult LocationNotFound { get; } =
        new(CopyManagementStatus.LocationNotFound, null);
    internal static CopyManagementResult RevisionConflict { get; } =
        new(CopyManagementStatus.RevisionConflict, null);
    internal static CopyManagementResult StateConflict { get; } =
        new(CopyManagementStatus.StateConflict, null);
    internal static CopyManagementResult Found(CopyDetailResponse copy) =>
        new(CopyManagementStatus.Found, copy);
    internal static CopyManagementResult Updated(CopyDetailResponse copy) =>
        new(CopyManagementStatus.Updated, copy);
}

internal enum CopyManagementStatus
{
    Found,
    Updated,
    Invalid,
    NotFound,
    Forbidden,
    LocationNotFound,
    RevisionConflict,
    StateConflict,
}

internal enum CopyAccessStatus
{
    Allowed,
    NotFound,
    Forbidden,
}
