using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Domain;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Intake.Features.PhoneCopies;

/// <summary>
/// Takes back a library that was copied from a phone, before the phone changes
/// over to this server. Two things must agree: the mark the library has carried
/// since it was made, and the revisions the phone saw. A book that somebody
/// changed or used since stays whole, and the library with it.
/// </summary>
internal sealed class LibraryTakeBackService(
    LegivumDbContext database,
    ICopiedLibraryRemover library,
    ICopiedReadingRemover readings,
    ICopiedToReadReader listed,
    IToReadImportUndo toRead)
{
    internal const int MaximumBooks = 10_000;
    internal const int MaximumRecords = 200_000;
    private const int MaximumNamedBooks = 100;

    /// <summary>Says what taking back would do. Changes nothing.</summary>
    internal async Task<LibraryTakeBackResult> PreviewAsync(
        Guid accountId,
        Guid libraryId,
        CopiedLibraryRecords? copied,
        CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refused)
        {
            return new(refused);
        }
        if (!IsValid(copied))
        {
            return new(LibraryTakeBackStatus.Invalid);
        }
        TakeBackPlan plan = await PlanAsync(accountId, libraryId, copied!, cancellationToken);
        return new(LibraryTakeBackStatus.Ok, plan.Describe(), plan.Token());
    }

    /// <summary>Removes what the token stands for, all or nothing.</summary>
    internal async Task<LibraryTakeBackResult> TakeBackAsync(
        Guid accountId,
        Guid libraryId,
        TakeBackLibraryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Asked before the locks too, so that nobody can hold up a library that
        // is not theirs.
        if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refused)
        {
            return new(refused);
        }
        if (!IsValid(request.Copied))
        {
            return new(LibraryTakeBackStatus.Invalid);
        }
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await library.LockAsync(libraryId, cancellationToken);
            await toRead.LockAsync(accountId, cancellationToken);
            // Everything is read after the locks.
            if (await AuthorizeAsync(accountId, libraryId, cancellationToken) is { } refusedNow)
            {
                return new(refusedNow);
            }
            TakeBackPlan plan = await PlanAsync(accountId, libraryId, request.Copied, cancellationToken);
            if (plan.IsEmpty)
            {
                // It was taken back before, and the answer was lost.
                return new(LibraryTakeBackStatus.Ok, plan.Describe());
            }
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(plan.Token()),
                    Encoding.UTF8.GetBytes(request.ConfirmationToken ?? string.Empty)) ||
                !await readings.RemoveAsync(accountId, plan.Readings, cancellationToken))
            {
                return new(LibraryTakeBackStatus.Changed);
            }
            await toRead.StageAsync(accountId, plan.EntryIds, [], cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
            if (plan.Rest.Stay is null)
            {
                // Lists imported into it, all of whose books are gone.
                await database.Set<BookImport>()
                    .Where(import => import.LibraryId == libraryId)
                    .ExecuteDeleteAsync(cancellationToken);
            }
            if (!await library.RemoveAsync(libraryId, plan.Books, plan.Rest, cancellationToken))
            {
                return new(LibraryTakeBackStatus.Changed);
            }
            await transaction.CommitAsync(cancellationToken);
            return new(LibraryTakeBackStatus.Ok, plan.Describe());
        }
        catch (Exception exception) when (StateOf(exception) is { } status)
        {
            return new(status);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    private async Task<TakeBackPlan> PlanAsync(
        Guid accountId,
        Guid libraryId,
        CopiedLibraryRecords copied,
        CancellationToken cancellationToken)
    {
        var copiedBooks = copied.Books.ToDictionary(book => book.CopyId);
        IReadOnlyList<HeldCopiedBook> held = await library.InspectAsync(
            libraryId,
            [
                .. copied.Books.Select(book => new CopiedLibraryBook(
                    book.CopyId, book.CopyRevision, book.DetailsRevision, book.CoverRevision)),
            ],
            cancellationToken);
        // Only a book that is as the copying left it can go, and it has a work of
        // its own.
        HeldCopiedBook[] untouched = [.. held.Where(book => book.Use == AddedBookUse.Unchanged)];
        IReadOnlyDictionary<Guid, HeldReadingParts> parts = await readings.InspectAsync(
            accountId,
            [
                .. untouched.Select(book =>
                {
                    CopiedBookRecords known = copiedBooks[book.Book.CopyId];
                    return new CopiedReadingParts(
                        book.WorkId,
                        known.RatingRevision,
                        known.Attempts ?? [],
                        known.Sessions ?? [],
                        known.Notes ?? []);
                }),
            ],
            cancellationToken);
        IReadOnlyDictionary<Guid, HeldToRead> entries = await listed.InspectAsync(
            accountId,
            [
                .. untouched.Select(book =>
                    new CopiedToRead(book.WorkId, copiedBooks[book.Book.CopyId].ToReadEntry)),
            ],
            cancellationToken);

        var kept = new List<KeptCopiedBookResponse>();
        var going = new List<HeldCopiedBook>();
        foreach (HeldCopiedBook book in held)
        {
            if (Reason(book) is string reason)
            {
                kept.Add(new(book.Title, reason));
            }
            else
            {
                going.Add(book);
            }
        }
        HeldToRead[] goingEntries =
            [.. going.Select(book => entries[book.WorkId]).Where(entry => entry.EntryId is not null)];
        return new TakeBackPlan(
            libraryId,
            going,
            [.. going.Select(book => parts[book.WorkId])],
            [.. goingEntries.Select(entry => entry.EntryId!.Value)],
            goingEntries.Count(entry => entry.IsListed),
            await library.FindRestAsync(
                libraryId,
                [.. copied.LocationIds ?? []],
                [.. going.Select(book => book.Book.CopyId)],
                cancellationToken),
            kept);

        string? Reason(HeldCopiedBook book) => book.Use switch
        {
            null => "New",
            AddedBookUse.Unchanged when parts[book.WorkId].Use == AddedReadingUse.Changed => "Reading",
            AddedBookUse.Unchanged when entries[book.WorkId].Use == CopiedToReadUse.Changed => "ToRead",
            AddedBookUse.Unchanged when parts[book.WorkId].Use == AddedReadingUse.InUse ||
                entries[book.WorkId].Use == CopiedToReadUse.InUse => "InUse",
            AddedBookUse.Unchanged => null,
            AddedBookUse use => use.ToString(),
        };
    }

    private async Task<LibraryTakeBackStatus?> AuthorizeAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await library.AuthorizeAsync(accountId, libraryId, cancellationToken) switch
        {
            CopiedLibraryAccess.Allowed => null,
            CopiedLibraryAccess.Forbidden => LibraryTakeBackStatus.Forbidden,
            CopiedLibraryAccess.NotCopied => LibraryTakeBackStatus.NotCopied,
            _ => LibraryTakeBackStatus.NotFound,
        };

    // A request can carry null where the contract has none.
    private static bool IsValid(CopiedLibraryRecords? copied)
    {
        if (copied?.Books is null ||
            copied.Books.Count > MaximumBooks ||
            (copied.LocationIds?.Count ?? 0) > MaximumBooks ||
            copied.Books.Any(book => book is null ||
                book.CopyId == Guid.Empty ||
                book.CopyRevision < 1 ||
                book.DetailsRevision < 1 ||
                book.CoverRevision < 0 ||
                book.RatingRevision < 1) ||
            copied.Books.DistinctBy(book => book.CopyId).Count() != copied.Books.Count)
        {
            return false;
        }
        RecordRevision?[] records =
        [
            .. copied.Books.SelectMany(book =>
                (book.Attempts ?? []).Concat(book.Sessions ?? []).Concat(book.Notes ?? [])),
            .. copied.Books.Where(book => book.ToReadEntry is not null).Select(book => book.ToReadEntry),
        ];
        return records.Length <= MaximumRecords &&
            records.All(record => record is { Revision: >= 1 } && record.Id != Guid.Empty);
    }

    private static LibraryTakeBackStatus? StateOf(Exception exception) =>
        exception is DbUpdateConcurrencyException
            ? LibraryTakeBackStatus.Changed
            : (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState switch
            {
                // Somebody used one of the books in this very moment. Nothing was
                // removed, and the reader looks again.
                PostgresErrorCodes.ForeignKeyViolation or
                PostgresErrorCodes.DeadlockDetected or
                PostgresErrorCodes.SerializationFailure => LibraryTakeBackStatus.Changed,
                PostgresErrorCodes.LockNotAvailable => LibraryTakeBackStatus.Busy,
                _ => null,
            };

    private sealed record TakeBackPlan(
        Guid LibraryId,
        IReadOnlyList<HeldCopiedBook> Books,
        IReadOnlyList<HeldReadingParts> Readings,
        IReadOnlyList<Guid> EntryIds,
        int ListedCount,
        CopiedLibraryRest Rest,
        IReadOnlyList<KeptCopiedBookResponse> Kept)
    {
        internal bool IsEmpty => Books.Count == 0 && Rest.PlaceIds.Count == 0 && Rest.Stay is not null;

        internal LibraryTakeBackResponse Describe() => new(
            new LibraryTakeBackCountResponse(
                Books.Count,
                Books.Sum(book => book.PhotoCount),
                Readings.Sum(part => part.Attempts.Count),
                Readings.Sum(part => part.Sessions.Count),
                Readings.Sum(part => part.Ratings.Count),
                Readings.Sum(part => part.Notes.Count),
                ListedCount,
                Rest.PlaceIds.Count),
            Rest.Stay is null,
            Rest.Stay?.ToString(),
            Kept.Count,
            [.. Kept.Take(MaximumNamedBooks)]);

        // Another set of records is another token, so nothing goes that the
        // reader was not told about.
        internal string Token() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\n', Removed().Order().Select(id => id.ToString("N")))
                .Insert(0, Rest.Stay is null ? "all\n" : "part\n"))));

        private IEnumerable<Guid> Removed() =>
            Books.SelectMany(book => new[] { book.Book.CopyId, book.CatalogEntryId })
                .Concat(Readings.SelectMany(part => part.ReadingIds.Concat(
                    part.Attempts
                        .Concat(part.Sessions)
                        .Concat(part.Ratings)
                        .Concat(part.Notes)
                        .Select(record => record.Id))))
                .Concat(EntryIds)
                .Concat(Rest.PlaceIds)
                .Append(LibraryId);
    }
}

internal enum LibraryTakeBackStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
    NotCopied,
    Changed,
    Busy,
}

internal sealed record LibraryTakeBackResult(
    LibraryTakeBackStatus Status,
    LibraryTakeBackResponse? Outcome = null,
    string? ConfirmationToken = null);
