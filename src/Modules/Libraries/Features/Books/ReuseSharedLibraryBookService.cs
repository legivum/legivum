using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class ReuseSharedLibraryBookService(
    LegivumDbContext database,
    ISharedCatalogBindingWriter bindingWriter,
    TimeProvider timeProvider)
{
    private const string CreationRequestConstraint = "ux_copies_creator_request";
    private const string LibraryEditionConstraint = "ux_library_editions_library_edition";
    private const int MaximumBindingAttempts = 3;

    internal async Task<ReuseSharedLibraryBookResult> AddAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid requestId,
        ReuseSharedBookRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request);
        Guid sharedEditionId = request.SharedEditionId;
        bool hideFromPublic = request.HideFromPublic;
        Guid? locationId = request.LocationId;
        if (libraryId == Guid.Empty || requestId == Guid.Empty || sharedEditionId == Guid.Empty)
        {
            throw new ArgumentException("Shared book identity is invalid.");
        }
        if (!Enum.TryParse(request.CopyMedium, ignoreCase: false, out CopyMedium medium) ||
            !Enum.IsDefined(medium))
        {
            return ReuseSharedLibraryBookResult.Invalid;
        }
        CopyDetails details;
        try
        {
            details = CopyDetails.Create(
                request.Binding,
                request.Condition,
                request.AcquiredOn,
                request.AcquisitionSource,
                request.Note);
        }
        catch (ArgumentException)
        {
            return ReuseSharedLibraryBookResult.Invalid;
        }

        ReuseSharedLibraryBookStatus access = await AuthorizeAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access != ReuseSharedLibraryBookStatus.Created)
        {
            return new ReuseSharedLibraryBookResult(access, null);
        }

        if (locationId is Guid requestedLocation &&
            (requestedLocation == Guid.Empty || medium != CopyMedium.Physical))
        {
            return ReuseSharedLibraryBookResult.LocationMediumConflict;
        }

        byte[] fingerprint = SharedBookRequestFingerprint.Compute(
            libraryId,
            sharedEditionId,
            medium,
            hideFromPublic,
            locationId,
            details);
        Copy? existing = await FindExistingAsync(actor.AccountId, requestId, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, libraryId, fingerprint);
        }

        if (locationId is Guid location &&
            !await LocationBelongsToLibraryAsync(location, libraryId, cancellationToken))
        {
            // A missing location and a location owned by another library answer
            // the same way so a caller cannot probe cross-library identifiers.
            return ReuseSharedLibraryBookResult.LocationNotFound;
        }

        for (int attempt = 1; attempt <= MaximumBindingAttempts; attempt++)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            SharedCatalogBindingReference? binding = await bindingWriter.StageAsync(
                new SharedCatalogBindingRequest(
                    libraryId,
                    new CatalogEditionId(sharedEditionId)),
                cancellationToken);
            if (binding is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ReuseSharedLibraryBookResult.SharedEditionNotFound;
            }
            if (!IsCompatible(binding.Format, medium) ||
                (details.Binding is not null && binding.Format != CatalogEditionFormat.Print))
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return ReuseSharedLibraryBookResult.Invalid;
            }

            Copy copy = Copy.Create(
                libraryId,
                binding.CatalogEntryId,
                binding.Format,
                actor.AccountId,
                requestId,
                fingerprint,
                medium,
                timeProvider.GetUtcNow(),
                hideFromPublic,
                locationId,
                details);
            database.Add(copy);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return ReuseSharedLibraryBookResult.Created(ToResponse(copy));
            }
            catch (DbUpdateException exception) when (IsConstraint(exception, CreationRequestConstraint))
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return await ResolveCreationRaceAsync(
                    actor,
                    libraryId,
                    requestId,
                    fingerprint,
                    cancellationToken);
            }
            catch (DbUpdateException exception) when (
                attempt < MaximumBindingAttempts &&
                IsConstraint(exception, LibraryEditionConstraint))
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                Copy? raced = await FindExistingAsync(
                    actor.AccountId,
                    requestId,
                    cancellationToken);
                if (raced is not null)
                {
                    return Replay(raced, libraryId, fingerprint);
                }
            }
        }

        throw new InvalidOperationException("Shared catalog binding retry budget was exhausted.");
    }

    private async Task<ReuseSharedLibraryBookResult> ResolveCreationRaceAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid requestId,
        byte[] fingerprint,
        CancellationToken cancellationToken)
    {
        ReuseSharedLibraryBookStatus access = await AuthorizeAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        if (access != ReuseSharedLibraryBookStatus.Created)
        {
            return new ReuseSharedLibraryBookResult(access, null);
        }
        Copy? raced = await FindExistingAsync(actor.AccountId, requestId, cancellationToken);
        return raced is null
            ? throw new InvalidOperationException("The idempotent copy could not be resolved.")
            : Replay(raced, libraryId, fingerprint);
    }

    private async Task<ReuseSharedLibraryBookStatus> AuthorizeAsync(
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
            return ReuseSharedLibraryBookStatus.NotFound;
        }
        return LibraryBookAccessPolicy.CanAdd(role.Value)
            ? ReuseSharedLibraryBookStatus.Created
            : ReuseSharedLibraryBookStatus.Forbidden;
    }

    private Task<Copy?> FindExistingAsync(
        Guid accountId,
        Guid requestId,
        CancellationToken cancellationToken) =>
        database.Set<Copy>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                copy => copy.CreatedByAccountId == accountId &&
                        copy.CreationRequestId == requestId,
                cancellationToken);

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

    private static ReuseSharedLibraryBookResult Replay(
        Copy copy,
        Guid libraryId,
        byte[] fingerprint) =>
        copy.LibraryId == libraryId &&
        CryptographicOperations.FixedTimeEquals(copy.RequestFingerprint, fingerprint)
            ? ReuseSharedLibraryBookResult.Replayed(ToResponse(copy))
            : ReuseSharedLibraryBookResult.Conflict;

    private static bool IsCompatible(CatalogEditionFormat format, CopyMedium medium) =>
        format switch
        {
            CatalogEditionFormat.Print => medium == CopyMedium.Physical,
            CatalogEditionFormat.EBook => medium == CopyMedium.Digital,
            CatalogEditionFormat.Audiobook => medium is CopyMedium.Physical or CopyMedium.Digital,
            _ => false,
        };

    private static bool IsConstraint(DbUpdateException exception, string constraintName)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                    string.Equals(postgres.ConstraintName, constraintName, StringComparison.Ordinal);
            }
        }
        return false;
    }

    private static BookCopyResponse ToResponse(Copy copy) => new(
        copy.Id,
        copy.LibraryId,
        copy.CatalogEntryId,
        copy.CatalogFormat,
        copy.Medium.ToString(),
        copy.State.ToString(),
        copy.HideFromPublic,
        copy.CreatedAt);
}

internal static class SharedBookRequestFingerprint
{
    // Version 3 adds the optional location assignment to the idempotency key so
    // that replays with the same location succeed while a changed location is a
    // conflict.
    internal static byte[] Compute(
        Guid libraryId,
        Guid sharedEditionId,
        CopyMedium medium,
        bool hideFromPublic,
        Guid? locationId,
        CopyDetails? details = null)
    {
        Span<byte> payload = stackalloc byte[52];
        payload[0] = 3;
        if (!libraryId.TryWriteBytes(payload[1..17], bigEndian: true, out int libraryBytes) ||
            !sharedEditionId.TryWriteBytes(payload[17..33], bigEndian: true, out int editionBytes) ||
            libraryBytes != 16 || editionBytes != 16)
        {
            throw new InvalidOperationException("The shared book identity could not be encoded.");
        }
        payload[33] = checked((byte)medium);
        payload[34] = hideFromPublic ? (byte)1 : (byte)0;
        if (locationId is Guid location)
        {
            payload[35] = 1;
            if (!location.TryWriteBytes(payload[36..52], bigEndian: true, out int locationBytes) ||
                locationBytes != 16)
            {
                throw new InvalidOperationException("The shared book identity could not be encoded.");
            }
        }
        return SHA256.HashData([.. payload, .. BookRequestFingerprint.EncodeDetails(details)]);
    }
}

internal sealed record ReuseSharedLibraryBookResult(
    ReuseSharedLibraryBookStatus Status,
    BookCopyResponse? Book)
{
    internal static ReuseSharedLibraryBookResult Invalid { get; } =
        new(ReuseSharedLibraryBookStatus.Invalid, null);
    internal static ReuseSharedLibraryBookResult SharedEditionNotFound { get; } =
        new(ReuseSharedLibraryBookStatus.SharedEditionNotFound, null);
    internal static ReuseSharedLibraryBookResult LocationNotFound { get; } =
        new(ReuseSharedLibraryBookStatus.LocationNotFound, null);
    internal static ReuseSharedLibraryBookResult LocationMediumConflict { get; } =
        new(ReuseSharedLibraryBookStatus.LocationMediumConflict, null);
    internal static ReuseSharedLibraryBookResult Conflict { get; } =
        new(ReuseSharedLibraryBookStatus.Conflict, null);
    internal static ReuseSharedLibraryBookResult Created(BookCopyResponse book) =>
        new(ReuseSharedLibraryBookStatus.Created, book);
    internal static ReuseSharedLibraryBookResult Replayed(BookCopyResponse book) =>
        new(ReuseSharedLibraryBookStatus.Replayed, book);
}

internal enum ReuseSharedLibraryBookStatus
{
    Created,
    Replayed,
    Conflict,
    Invalid,
    NotFound,
    Forbidden,
    SharedEditionNotFound,
    LocationNotFound,
    LocationMediumConflict,
}
