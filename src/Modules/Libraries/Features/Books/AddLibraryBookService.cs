using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class AddLibraryBookService(
    LegivumDbContext database,
    ICatalogDraftWriter catalogDraftWriter,
    TimeProvider timeProvider)
{
    private const string CreationRequestConstraint = "ux_copies_creator_request";

    internal async Task<AddLibraryBookResult> AddAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid requestId,
        ManualBookDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(draft);
        if (libraryId == Guid.Empty ||
            requestId == Guid.Empty ||
            draft.CatalogDraft.LibraryId != libraryId)
        {
            throw new ArgumentException("Book creation identity is invalid.");
        }

        AddLibraryBookStatus access = await AuthorizeAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access != AddLibraryBookStatus.Created)
        {
            return new AddLibraryBookResult(access, null);
        }

        if (draft.LocationId is Guid requestedLocation &&
            (requestedLocation == Guid.Empty || draft.Medium != CopyMedium.Physical))
        {
            return AddLibraryBookResult.LocationMediumConflict;
        }

        Copy? existing = await FindExistingAsync(
            actor.AccountId,
            requestId,
            cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, libraryId, draft.Fingerprint);
        }

        if (draft.LocationId is Guid locationId &&
            !await LocationBelongsToLibraryAsync(locationId, libraryId, cancellationToken))
        {
            // A missing location and a location owned by another library answer
            // the same way so a caller cannot probe cross-library identifiers.
            return AddLibraryBookResult.LocationNotFound;
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        CatalogDraftReference catalog = catalogDraftWriter.StageManualDraft(
            draft.CatalogDraft);
        Copy copy = Copy.Create(
            libraryId,
            catalog.CatalogEntryId,
            draft.CatalogDraft.Format,
            actor.AccountId,
            requestId,
            draft.Fingerprint,
            draft.Medium,
            OriginalTime.Of(draft.AddedAt, timeProvider.GetUtcNow()),
            draft.HideFromPublic,
            draft.LocationId,
            draft.Details);
        database.Add(copy);

        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return AddLibraryBookResult.Created(ToResponse(copy));
        }
        catch (DbUpdateException exception) when (IsCreationRequestConflict(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();

            AddLibraryBookStatus replayAccess = await AuthorizeAsync(
                actor.AccountId,
                libraryId,
                cancellationToken);
            if (replayAccess != AddLibraryBookStatus.Created)
            {
                return new AddLibraryBookResult(replayAccess, null);
            }

            Copy? raced = await FindExistingAsync(
                actor.AccountId,
                requestId,
                cancellationToken);
            if (raced is null)
            {
                throw;
            }
            return Replay(raced, libraryId, draft.Fingerprint);
        }
    }

    private async Task<AddLibraryBookStatus> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return AddLibraryBookStatus.NotFound;
        }
        return LibraryBookAccessPolicy.CanAdd(role.Value)
            ? AddLibraryBookStatus.Created
            : AddLibraryBookStatus.Forbidden;
    }

    private Task<bool> LocationBelongsToLibraryAsync(
        Guid locationId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        database.Set<Location>()
            .AsNoTracking()
            .AnyAsync(
                location =>
                    location.Id == locationId &&
                    location.LibraryId == libraryId,
                cancellationToken);

    private Task<Copy?> FindExistingAsync(
        Guid accountId,
        Guid requestId,
        CancellationToken cancellationToken) =>
        database.Set<Copy>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                copy =>
                    copy.CreatedByAccountId == accountId &&
                    copy.CreationRequestId == requestId,
                cancellationToken);

    private static AddLibraryBookResult Replay(
        Copy copy,
        Guid libraryId,
        byte[] fingerprint) =>
        copy.LibraryId == libraryId &&
        CryptographicOperations.FixedTimeEquals(
            copy.RequestFingerprint,
            fingerprint)
            ? AddLibraryBookResult.Replayed(ToResponse(copy))
            : AddLibraryBookResult.Conflict;

    private static bool IsCreationRequestConflict(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgresException)
            {
                return postgresException.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(
                        postgresException.ConstraintName,
                        CreationRequestConstraint,
                        StringComparison.Ordinal);
            }
        }
        return false;
    }

    private static BookCopyResponse ToResponse(Copy copy) =>
        new(
            copy.Id,
            copy.LibraryId,
            copy.CatalogEntryId,
            copy.CatalogFormat,
            copy.Medium.ToString(),
            copy.State.ToString(),
            copy.HideFromPublic,
            copy.CreatedAt);
}

internal sealed record AddLibraryBookResult(
    AddLibraryBookStatus Status,
    BookCopyResponse? Book)
{
    internal static AddLibraryBookResult Conflict { get; } =
        new(AddLibraryBookStatus.Conflict, null);

    internal static AddLibraryBookResult LocationNotFound { get; } =
        new(AddLibraryBookStatus.LocationNotFound, null);

    internal static AddLibraryBookResult LocationMediumConflict { get; } =
        new(AddLibraryBookStatus.LocationMediumConflict, null);

    internal static AddLibraryBookResult Created(BookCopyResponse book) =>
        new(AddLibraryBookStatus.Created, book);

    internal static AddLibraryBookResult Replayed(BookCopyResponse book) =>
        new(AddLibraryBookStatus.Replayed, book);
}

internal enum AddLibraryBookStatus
{
    Created,
    Replayed,
    Conflict,
    NotFound,
    Forbidden,
    LocationNotFound,
    LocationMediumConflict,
}
