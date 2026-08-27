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
        Guid sharedEditionId,
        string? copyMedium,
        bool hideFromPublic,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (libraryId == Guid.Empty || requestId == Guid.Empty || sharedEditionId == Guid.Empty)
        {
            throw new ArgumentException("Shared book identity is invalid.");
        }
        if (!Enum.TryParse(copyMedium, ignoreCase: false, out CopyMedium medium) ||
            !Enum.IsDefined(medium))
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

        byte[] fingerprint = SharedBookRequestFingerprint.Compute(
            libraryId,
            sharedEditionId,
            medium,
            hideFromPublic);
        Copy? existing = await FindExistingAsync(actor.AccountId, requestId, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, libraryId, fingerprint);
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
            if (!IsCompatible(binding.Format, medium))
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
                hideFromPublic);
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
    internal static byte[] Compute(
        Guid libraryId,
        Guid sharedEditionId,
        CopyMedium medium,
        bool hideFromPublic)
    {
        Span<byte> payload = stackalloc byte[35];
        payload[0] = 2;
        if (!libraryId.TryWriteBytes(payload[1..17], bigEndian: true, out int libraryBytes) ||
            !sharedEditionId.TryWriteBytes(payload[17..33], bigEndian: true, out int editionBytes) ||
            libraryBytes != 16 || editionBytes != 16)
        {
            throw new InvalidOperationException("The shared book identity could not be encoded.");
        }
        payload[33] = checked((byte)medium);
        payload[34] = hideFromPublic ? (byte)1 : (byte)0;
        return SHA256.HashData(payload);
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
}
