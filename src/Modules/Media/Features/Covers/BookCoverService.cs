using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Contracts;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Media.Features.Covers;

internal enum BookCoverStatus { Ok, NotFound, Forbidden, Conflict, Unavailable, Invalid, TooLarge, Busy }

internal sealed record BookCoverReadResult(BookCoverStatus Status, BookCoverResponse? Metadata = null, byte[]? Content = null);
internal sealed record BookCoverMutationResult(BookCoverStatus Status, BookCoverMutationResponse? Cover = null);

internal sealed class BookCoverService(
    LegivumDbContext database,
    ILibraryBookAccessReader accessReader,
    ICoverObjectStore objects,
    CoverImageProcessor processor,
    TimeProvider clock)
{
    internal async Task<BookCoverReadResult> ReadAsync(Guid accountId, Guid libraryId, Guid catalogEntryId,
        CoverSide? content, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await CoverStorageBarrier.TryAcquireReadAsync(database, cancellationToken)) return new(BookCoverStatus.Unavailable);
        LibraryBookAccess access = await accessReader.ReadAsync(accountId, libraryId, catalogEntryId, false, cancellationToken);
        if (access == LibraryBookAccess.NotFound) return new(BookCoverStatus.NotFound);
        CoverSnapshot? current = await (
            from cover in FindCover(libraryId, catalogEntryId).AsNoTracking()
            join front in database.Set<CoverObject>().AsNoTracking() on cover.ObjectId equals front.Id into fronts
            from front in fronts.DefaultIfEmpty()
            join spine in database.Set<CoverObject>().AsNoTracking() on cover.SpineObjectId equals spine.Id into spines
            from spine in spines.DefaultIfEmpty()
            select new CoverSnapshot(cover.Revision, front, spine, cover.Design))
            .SingleOrDefaultAsync(cancellationToken);
        var metadata = new BookCoverResponse(current?.Revision ?? 0, current?.Front is not null,
            access == LibraryBookAccess.Edit, current?.Front?.Width, current?.Front?.Height, current?.Design,
            current?.Spine is not null);
        if (content is null) return new(BookCoverStatus.Ok, metadata);
        CoverObject? photo = content == CoverSide.Spine ? current?.Spine : current?.Front;
        if (photo is null) return new(BookCoverStatus.NotFound);
        if (photo.State != CoverObjectState.Ready) return new(BookCoverStatus.Unavailable);
        try
        {
            byte[] bytes = await objects.ReadAsync(photo.Id, photo.Bytes, photo.Sha256, cancellationToken);
            return new(BookCoverStatus.Ok, metadata, bytes);
        }
        catch (IOException)
        {
            return new(BookCoverStatus.Unavailable);
        }
    }

    private sealed record CoverSnapshot(long Revision, CoverObject? Front, CoverObject? Spine, string? Design);

    internal async Task<BookCoverMutationResult> UploadAsync(Guid accountId, Guid libraryId, Guid catalogEntryId, CoverSide side,
        long expectedRevision, Guid operationId, Stream input, CancellationToken cancellationToken)
    {
        BookCoverStatus? denied = await CheckEditAsync(accountId, libraryId, catalogEntryId, false, cancellationToken);
        if (denied is not null) return new(denied.Value);
        using IDisposable? slot = processor.TryAcquire();
        if (slot is null) return new(BookCoverStatus.Busy);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[64 * 1024];
        try
        {
            int count;
            while ((count = await input.ReadAsync(chunk, timeout.Token)) != 0)
            {
                if (buffer.Length + count > CoverImageProcessor.MaximumInputBytes) return new(BookCoverStatus.TooLarge);
                await buffer.WriteAsync(chunk.AsMemory(0, count), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(BookCoverStatus.Invalid);
        }
        byte[] inputBytes = buffer.ToArray();
        string inputHash = Convert.ToHexStringLower(SHA256.HashData(inputBytes));
        EncodedCover? encoded = await Task.Run(() => CoverImageProcessor.Encode(inputBytes, cancellationToken), cancellationToken);
        if (encoded is null) return new(BookCoverStatus.Invalid);
        // A spine stands upright on the shelf; anything wider is a mistake.
        if (side == CoverSide.Spine && encoded.Width > encoded.Height) return new(BookCoverStatus.Invalid);
        return await MutateAsync(accountId, libraryId, catalogEntryId, expectedRevision, operationId,
            Fingerprint(libraryId, catalogEntryId, expectedRevision, Action("PUT", side), inputHash), side, encoded, inputBytes.Length, cancellationToken);
    }

    internal Task<BookCoverMutationResult> RemoveAsync(Guid accountId, Guid libraryId, Guid catalogEntryId, CoverSide side,
        long expectedRevision, Guid operationId, CancellationToken cancellationToken) =>
        MutateAsync(accountId, libraryId, catalogEntryId, expectedRevision, operationId,
            Fingerprint(libraryId, catalogEntryId, expectedRevision, Action("DELETE", side), string.Empty), side, null, 0, cancellationToken);

    // The design is independent of the photo: the photo shows on the front
    // when present, the design everywhere else (and on the front without one).
    internal Task<BookCoverMutationResult> SetDesignAsync(Guid accountId, Guid libraryId, Guid catalogEntryId,
        long expectedRevision, Guid operationId, string? design, CancellationToken cancellationToken) =>
        !CoverDesign.IsValid(design)
            ? Task.FromResult(new BookCoverMutationResult(BookCoverStatus.Invalid))
            : MutateAsync(accountId, libraryId, catalogEntryId, expectedRevision, operationId,
                Fingerprint(libraryId, catalogEntryId, expectedRevision, "DESIGN", design ?? string.Empty),
                CoverSide.Front, null, 0, cancellationToken, new DesignChange(design));

    private sealed record DesignChange(string? Design);

    private async Task<BookCoverMutationResult> MutateAsync(Guid accountId, Guid libraryId, Guid catalogEntryId,
        long expectedRevision, Guid operationId, string fingerprint, CoverSide side, EncodedCover? encoded, int inputBytes,
        CancellationToken cancellationToken, DesignChange? designChange = null)
    {
        if (expectedRevision < 0 || operationId == Guid.Empty) return new(BookCoverStatus.Invalid);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await CoverStorageBarrier.TryAcquireAsync(database, cancellationToken)) return new(BookCoverStatus.Unavailable);
        try
        {
            BookCoverStatus? denied = await CheckEditAsync(accountId, libraryId, catalogEntryId, true, cancellationToken);
            if (denied is not null) return new(denied.Value);
            CoverOperation? replay = await database.Set<CoverOperation>().AsNoTracking().SingleOrDefaultAsync(
                operation => operation.AccountId == accountId && operation.OperationId == operationId, cancellationToken);
            if (replay is not null)
            {
                return replay.Fingerprint == fingerprint
                    ? new(BookCoverStatus.Ok, new(replay.ResultRevision, replay.ResultPresent, replay.ResultDesign, replay.ResultSpinePresent))
                    : new(BookCoverStatus.Conflict);
            }
            BookCover? cover = await FindCover(libraryId, catalogEntryId).SingleOrDefaultAsync(cancellationToken);
            if ((cover?.Revision ?? 0) != expectedRevision) return new(BookCoverStatus.Conflict);
            if (designChange is not null)
            {
                if (cover is null)
                {
                    cover = BookCover.Create(libraryId, catalogEntryId);
                    database.Add(cover);
                }
                if (!cover.TrySetDesign(expectedRevision, designChange.Design)) return new(BookCoverStatus.Conflict);
                database.Add(CoverOperation.Create(accountId, operationId, fingerprint, cover, clock.GetUtcNow()));
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new(BookCoverStatus.Ok, Describe(cover));
            }
            CoverObject? previous = cover?.ObjectOf(side) is Guid previousId
                ? await database.Set<CoverObject>().SingleAsync(item => item.Id == previousId, cancellationToken)
                : null;
            Guid? nextId = null;
            if (encoded is not null)
            {
                nextId = Guid.NewGuid();
                await objects.WriteAsync(nextId.Value, encoded.Bytes, cancellationToken);
                database.Add(CoverObject.Create(nextId.Value, Convert.ToHexStringLower(SHA256.HashData(encoded.Bytes)),
                    encoded.Bytes.Length, inputBytes, encoded.Width, encoded.Height, clock.GetUtcNow()));
            }
            if (cover is null)
            {
                cover = BookCover.Create(libraryId, catalogEntryId);
                database.Add(cover);
            }
            if (!cover.TryReplace(expectedRevision, side, nextId)) return new(BookCoverStatus.Conflict);
            previous?.Retire();
            database.Add(CoverOperation.Create(accountId, operationId, fingerprint, cover, clock.GetUtcNow()));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BookCoverStatus.Ok, Describe(cover));
        }
        catch (IOException)
        {
            // The old Ready reference survives rollback; any newly written file
            // is an unreferenced orphan for the durable maintenance path.
            return new(BookCoverStatus.Unavailable);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return new(BookCoverStatus.Unavailable);
        }
    }

    private IQueryable<BookCover> FindCover(Guid libraryId, Guid catalogEntryId) =>
        database.Set<BookCover>().Where(cover => cover.LibraryId == libraryId && cover.CatalogEntryId == catalogEntryId);

    private async Task<BookCoverStatus?> CheckEditAsync(Guid accountId, Guid libraryId, Guid catalogEntryId,
        bool lease, CancellationToken cancellationToken) =>
        await accessReader.ReadAsync(accountId, libraryId, catalogEntryId, lease, cancellationToken) switch
        {
            LibraryBookAccess.NotFound => BookCoverStatus.NotFound,
            LibraryBookAccess.Read => BookCoverStatus.Forbidden,
            _ => null,
        };

    private static BookCoverMutationResponse Describe(BookCover cover) =>
        new(cover.Revision, cover.ObjectId is not null, cover.Design, cover.SpineObjectId is not null);

    private static string Action(string verb, CoverSide side) =>
        side == CoverSide.Spine ? verb + "-SPINE" : verb;

    private static string Fingerprint(Guid libraryId, Guid catalogEntryId, long revision, string action, string inputHash) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"cover-v1|{libraryId:N}|{catalogEntryId:N}|{revision}|{action}|{inputHash}"))));
}
