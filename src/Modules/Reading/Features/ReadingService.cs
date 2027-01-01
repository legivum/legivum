using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingService(
    LegivumDbContext database,
    ICatalogReadingTargetReader catalogTargets,
    ILibraryReadingAccessReader libraryAccess,
    ILibraryReadingBookLocator bookLocator,
    ILibraryBookLookReader bookLooks,
    ReadingTitles titles,
    IEnumerable<IReadingCompletionHandler> completionHandlers,
    WorkRatingService ratings,
    TimeProvider timeProvider) : IReadingProgressMutationPort
{
    private const int MaximumPageSize = 50;
    private const int MaximumAttemptHistory = 100;
    private const int MaximumProgressHistory = 500;

    internal async Task<ReadingResult> StartAsync(
        Guid accountId,
        StartReadingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryParseTarget(request, out CatalogReadingTargetQuery? query) ||
            !TryParseStatus(request.Status ?? "Reading", out ReadingAttemptStatus status) ||
            status is not ReadingAttemptStatus.Reading and not ReadingAttemptStatus.Completed)
        {
            return ReadingResult.Invalid;
        }

        // The same start once more: what it began is there already.
        if (request.AttemptId is Guid known &&
            await FindOwnedAttemptAsync(accountId, known, cancellationToken) is OwnedAttempt repeated)
        {
            return ReadingResult.Existing(
                await ReadDetailAsync(accountId, repeated.Reading.Id, cancellationToken)
                ?? throw new InvalidOperationException("The repeated reading could not be read."));
        }

        CatalogReadingTarget? target = await catalogTargets.ReadAsync(query!, cancellationToken);
        if (target is null ||
            !await CanAccessTargetAsync(accountId, request, target, cancellationToken))
        {
            return ReadingResult.NotFound;
        }

        ReadingRecord? reading = await database.Set<ReadingRecord>()
            .Include(candidate => candidate.Attempts.Where(attempt =>
                attempt.TrashedAt == null &&
                (attempt.Status == ReadingAttemptStatus.Reading ||
                 attempt.Status == ReadingAttemptStatus.Paused)))
            .SingleOrDefaultAsync(candidate =>
                candidate.AccountId == accountId &&
                candidate.WorkId == target.WorkId,
                cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        try
        {
            if (reading is null)
            {
                reading = ReadingRecord.Create(
                    accountId,
                    target.WorkId,
                    target.Title,
                    now,
                    request.ReadingId);
                database.Add(reading);
            }
            if (status == ReadingAttemptStatus.Reading &&
                (request.FinishedOn is not null || request.FinishedYear is not null))
            {
                return ReadingResult.Invalid;
            }
            ReadingAttempt attempt = status == ReadingAttemptStatus.Completed
                ? reading.RecordEnded(
                    ReadingAttemptStatus.Completed,
                    target.EditionId,
                    request.CopyId,
                    request.StartedOn,
                    request.FinishedOn,
                    request.FinishedYear,
                    now,
                    request.AttemptId)
                : reading.StartAttempt(
                    target.EditionId,
                    request.CopyId,
                    request.StartedOn,
                    now,
                    request.AttemptId);
            await SaveAttemptAsync(reading, attempt, wasCompleted: false, now, cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.Invalid;
        }
        catch (InvalidOperationException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.StateConflict;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            database.ChangeTracker.Clear();
            return ReadingResult.StateConflict;
        }

        ReadingDetailResponse detail = await ReadDetailAsync(
            accountId,
            reading.Id,
            cancellationToken)
            ?? throw new InvalidOperationException("The created reading could not be read.");
        return ReadingResult.Created(detail);
    }

    internal async Task<ReadingResult> GetAsync(
        Guid accountId,
        Guid readingId,
        CancellationToken cancellationToken)
    {
        ReadingDetailResponse? detail = await ReadDetailAsync(
            accountId,
            readingId,
            cancellationToken);
        return detail is null ? ReadingResult.NotFound : ReadingResult.Found(detail);
    }

    internal async Task<ReadingResult> SetTimesAsync(
        Guid accountId,
        Guid readingId,
        SetReadingTimesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ReadingRecord? reading = await database.Set<ReadingRecord>().SingleOrDefaultAsync(
            candidate => candidate.Id == readingId && candidate.AccountId == accountId,
            cancellationToken);
        if (reading is null)
        {
            return ReadingResult.NotFound;
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        try
        {
            reading.RestoreTimes(
                OriginalTime.Of(request.CreatedAt, now),
                OriginalTime.Of(request.UpdatedAt, now));
        }
        catch (ArgumentException)
        {
            return ReadingResult.Invalid;
        }
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(accountId, readingId, cancellationToken);
    }

    internal async Task<ReadingResult> ListAsync(
        Guid accountId,
        int limit,
        string? cursorValue,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaximumPageSize ||
            !ReadingCursorCodec.TryDecodeOpenFirst(cursorValue, out bool amongOpen, out ReadingCursor cursor))
        {
            return ReadingResult.Invalid;
        }

        // Open readings come first, however many books were recorded since: the
        // first page is where a reader looks for the book they are in.
        var query = database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => reading.AccountId == accountId)
            .Select(reading => new
            {
                Reading = reading,
                IsOpen = reading.Attempts.Any(attempt =>
                    attempt.TrashedAt == null &&
                    (attempt.Status == ReadingAttemptStatus.Reading ||
                     attempt.Status == ReadingAttemptStatus.Paused)),
            });
        if (cursorValue is not null)
        {
            query = query.Where(row =>
                amongOpen && !row.IsOpen ||
                row.IsOpen == amongOpen &&
                (row.Reading.UpdatedAt < cursor.At ||
                 row.Reading.UpdatedAt == cursor.At &&
                 row.Reading.Id.CompareTo(cursor.Id) < 0));
        }

        List<ReadingListRow> rows = await query
            .OrderByDescending(row => row.IsOpen)
            .ThenByDescending(row => row.Reading.UpdatedAt)
            .ThenByDescending(row => row.Reading.Id)
            .Select(row => new ReadingListRow(
                row.Reading.Id,
                row.Reading.WorkId,
                row.Reading.TitleSnapshot,
                row.Reading.UpdatedAt,
                row.IsOpen))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        Guid[] readingIds = [.. rows.Select(row => row.Id)];
        List<ReadingAttemptRow> currentAttempts = await database.Set<ReadingAttempt>()
            .AsNoTracking()
            .Where(attempt =>
                readingIds.Contains(attempt.ReadingId) &&
                attempt.TrashedAt == null &&
                (attempt.Status == ReadingAttemptStatus.Reading ||
                 attempt.Status == ReadingAttemptStatus.Paused))
            .Select(attempt => ReadingAttemptRow.From(attempt))
            .ToListAsync(cancellationToken);
        Dictionary<Guid, ReadingProgressResponse> latestProgress = currentAttempts.Count == 0
            ? []
            : await ReadLatestProgressAsync(
                currentAttempts.Select(attempt => attempt.Id),
                cancellationToken);
        Dictionary<Guid, ReadingAttemptRow> attemptByReading = currentAttempts
            .ToDictionary(attempt => attempt.ReadingId);
        Guid[] endedIds = [.. rows.Where(row => !row.IsOpen).Select(row => row.Id)];
        ILookup<Guid, ReadingFinishRow> finishes = (await database.Set<ReadingAttempt>()
            .AsNoTracking()
            .Where(attempt => endedIds.Contains(attempt.ReadingId) && attempt.TrashedAt == null)
            .Select(attempt => new ReadingFinishRow(
                attempt.ReadingId,
                attempt.FinishedOn,
                attempt.FinishedYear))
            .ToListAsync(cancellationToken))
            .ToLookup(finish => finish.ReadingId);
        IReadOnlyDictionary<Guid, ReadingBookLocation> books = await bookLocator.LocateAsync(
            accountId,
            [.. rows.Select(row => new ReadingBookCandidate(
                row.WorkId,
                attemptByReading.GetValueOrDefault(row.Id)?.CopyId))],
            cancellationToken);

        IReadOnlyDictionary<Guid, CatalogBookProjection> named = await titles.ReadBooksAsync(
            books.Values,
            cancellationToken);
        IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks = await ReadLooksAsync(
            books.Values,
            cancellationToken);
        IReadOnlyDictionary<Guid, WorkRatingResponse> ratingByWork = await ratings.ReadAsync(
            accountId,
            [.. rows.Select(row => row.WorkId)],
            cancellationToken);

        IReadOnlyList<ReadingListItemResponse> items = [.. rows.Select(row =>
        {
            ReadingAttemptResponse? attempt = attemptByReading.TryGetValue(row.Id, out ReadingAttemptRow? value)
                ? ToAttemptResponse(value, latestProgress.GetValueOrDefault(value.Id), [], false)
                : null;
            // Of several readings the latest one; an unknown end comes last.
            ReadingFinishRow? finish = finishes[row.Id]
                .OrderByDescending(ended => ended.FinishedOn?.Year ?? ended.FinishedYear ?? 0)
                .ThenByDescending(ended => ended.FinishedOn)
                .FirstOrDefault();
            return new ReadingListItemResponse(
                row.Id,
                row.WorkId,
                CurrentTitle(books.GetValueOrDefault(row.WorkId), named) ?? row.Title,
                row.ActivityAt,
                attempt,
                ToBookResponse(books.GetValueOrDefault(row.WorkId), looks),
                ratingByWork.GetValueOrDefault(row.WorkId),
                finish?.FinishedOn,
                finish?.FinishedYear);
        })];
        string? nextCursor = hasMore && rows.Count != 0
            ? ReadingCursorCodec.EncodeOpenFirst(
                rows[^1].IsOpen,
                new ReadingCursor(rows[^1].ActivityAt, rows[^1].Id))
            : null;
        return ReadingResult.Listed(new ReadingListResponse(items, nextCursor));
    }

    internal async Task<ReadingResult> GetStatesAsync(
        Guid accountId,
        string? workIdsValue,
        CancellationToken cancellationToken)
    {
        if (!TryParseWorkIds(workIdsValue, out Guid[] workIds))
        {
            return ReadingResult.Invalid;
        }

        List<ReadingStateResponse> states = await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading =>
                reading.AccountId == accountId &&
                workIds.Contains(reading.WorkId))
            .Select(reading => new ReadingStateResponse(
                reading.WorkId,
                reading.Id,
                reading.Attempts
                    .Where(attempt =>
                        attempt.TrashedAt == null &&
                        (attempt.Status == ReadingAttemptStatus.Reading ||
                         attempt.Status == ReadingAttemptStatus.Paused))
                    .Select(attempt => attempt.Status.ToString())
                    .SingleOrDefault(),
                reading.Attempts.Any(attempt =>
                    attempt.TrashedAt == null &&
                    attempt.Status == ReadingAttemptStatus.Completed),
                null))
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<Guid, WorkRatingResponse> ratingByWork = await ratings.ReadAsync(
            accountId,
            workIds,
            cancellationToken);
        HashSet<Guid> readWorkIds = [.. states.Select(state => state.WorkId)];
        states =
        [
            .. states.Select(state => state with
            {
                Rating = ratingByWork.GetValueOrDefault(state.WorkId),
            }),
            .. ratingByWork
                .Where(rated => !readWorkIds.Contains(rated.Key))
                .Select(rated => new ReadingStateResponse(rated.Key, null, null, false, rated.Value)),
        ];
        return ReadingResult.StatesListed(new ReadingStateListResponse(states));
    }

    internal async Task<ReadingResult> ChangeStatusAsync(
        Guid accountId,
        Guid attemptId,
        ChangeReadingStatusRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedRevision < 1 ||
            !TryParseStatus(request.Status, out ReadingAttemptStatus status))
        {
            return ReadingResult.Invalid;
        }

        OwnedAttempt? owned = await FindOwnedAttemptAsync(
            accountId,
            attemptId,
            cancellationToken);
        if (owned is null)
        {
            return ReadingResult.NotFound;
        }
        ReadingAttempt attempt = owned.Attempt;
        if (attempt.Revision != request.ExpectedRevision)
        {
            return ReadingResult.RevisionConflict;
        }

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            attempt.ChangeStatus(status, request.FinishedOn, now);
            owned.Reading.RecordActivity(now);
            await SaveAttemptAsync(owned.Reading, attempt, wasCompleted: false, now, cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.Invalid;
        }
        catch (InvalidOperationException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.StateConflict;
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.RevisionConflict;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            database.ChangeTracker.Clear();
            return ReadingResult.RevisionConflict;
        }

        ReadingAttemptResponse response = await ReadOwnedAttemptAsync(
            accountId,
            attemptId,
            cancellationToken)
            ?? throw new InvalidOperationException("The updated reading attempt could not be read.");
        return ReadingResult.Updated(response);
    }

    internal Task<ReadingResult> CorrectHistoryAsync(
        Guid accountId,
        Guid attemptId,
        CorrectReadingHistoryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryParseStatus(request.Status, out ReadingAttemptStatus status))
        {
            return Task.FromResult(ReadingResult.Invalid);
        }
        return MutateAttemptAsync(
            accountId,
            attemptId,
            request.ExpectedRevision,
            (attempt, now) => attempt.CorrectHistory(
                status,
                request.StartedOn,
                request.FinishedOn,
                request.FinishedYear,
                now),
            cancellationToken);
    }

    internal Task<ReadingResult> ReopenAsync(
        Guid accountId,
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return MutateAttemptAsync(
            accountId,
            attemptId,
            request.ExpectedRevision,
            static (attempt, now) => attempt.Reopen(now),
            cancellationToken);
    }

    internal Task<ReadingResult> MoveToTrashAsync(
        Guid accountId,
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return MutateAttemptAsync(
            accountId,
            attemptId,
            request.ExpectedRevision,
            static (attempt, now) => attempt.MoveToTrash(now),
            cancellationToken);
    }

    internal Task<ReadingResult> RestoreAsync(
        Guid accountId,
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return MutateAttemptAsync(
            accountId,
            attemptId,
            request.ExpectedRevision,
            static (attempt, now) => attempt.Restore(now),
            cancellationToken);
    }

    private async Task<ReadingResult> MutateAttemptAsync(
        Guid accountId,
        Guid attemptId,
        long expectedRevision,
        Action<ReadingAttempt, DateTimeOffset> mutation,
        CancellationToken cancellationToken)
    {
        if (expectedRevision < 1)
        {
            return ReadingResult.Invalid;
        }
        OwnedAttempt? owned = await FindOwnedAttemptAsync(accountId, attemptId, cancellationToken);
        if (owned is null)
        {
            return ReadingResult.NotFound;
        }
        if (owned.Attempt.Revision != expectedRevision)
        {
            return ReadingResult.RevisionConflict;
        }

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            bool wasCompleted = owned.Attempt.Status == ReadingAttemptStatus.Completed;
            mutation(owned.Attempt, now);
            owned.Reading.RecordActivity(now);
            await SaveAttemptAsync(owned.Reading, owned.Attempt, wasCompleted, now, cancellationToken);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.Invalid;
        }
        catch (InvalidOperationException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.StateConflict;
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.RevisionConflict;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            database.ChangeTracker.Clear();
            return ReadingResult.StateConflict;
        }

        ReadingAttemptResponse response = await ReadOwnedAttemptAsync(
            accountId,
            attemptId,
            cancellationToken)
            ?? throw new InvalidOperationException("The updated reading attempt could not be read.");
        return ReadingResult.Updated(response);
    }

    internal async Task<ReadingResult> AppendProgressAsync(
        Guid accountId,
        Guid attemptId,
        AppendReadingProgressRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(
            cancellationToken);
        await AcquireProgressMutationLockAsync(attemptId, cancellationToken);
        ReadingProgressMutationResult staged = await StageProgressAsync(
            accountId,
            attemptId,
            request,
            cancellationToken);
        if (staged.Status != ReadingProgressMutationStatus.Staged)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return MapStagedProgress(staged.Status);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return ReadingResult.RevisionConflict;
        }

        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            database.ChangeTracker.Clear();
            return ReadingResult.RevisionConflict;
        }

        ReadingAttemptResponse response = await ReadOwnedAttemptAsync(
            accountId,
            attemptId,
            cancellationToken)
            ?? throw new InvalidOperationException("The updated reading attempt could not be read.");
        return ReadingResult.Updated(response);
    }

    Task<bool> IReadingProgressMutationPort.IsOwnedAsync(
        Guid accountId,
        Guid attemptId,
        CancellationToken cancellationToken) =>
        database.Set<ReadingRecord>()
            .AsNoTracking()
            .AnyAsync(
                reading => reading.AccountId == accountId &&
                    reading.Attempts.Any(attempt => attempt.Id == attemptId),
                cancellationToken);

    async Task<ReadingProgressMutationResult> IReadingProgressMutationPort.StageAsync(
        Guid accountId,
        Guid attemptId,
        AppendReadingProgressRequest request,
        CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Cross-module reading progress must be staged in a transaction.");
        }

        await AcquireProgressMutationLockAsync(attemptId, cancellationToken);
        return await StageProgressAsync(accountId, attemptId, request, cancellationToken);
    }

    private async Task AcquireProgressMutationLockAsync(
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Reading progress mutations must run in a transaction.");
        }

        string lockKey = $"reading-progress:{attemptId:D}";
        _ = await database.Database.SqlQuery<int>(
                $"SELECT 1 AS \"Value\" FROM pg_advisory_xact_lock(hashtextextended({lockKey}, 0))")
            .SingleAsync(cancellationToken);
    }

    private async Task<ReadingProgressMutationResult> StageProgressAsync(
        Guid accountId,
        Guid attemptId,
        AppendReadingProgressRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedRevision < 1 ||
            !Enum.TryParse(request.Unit, ignoreCase: true, out ReadingProgressUnit unit))
        {
            return new(ReadingProgressMutationStatus.Invalid);
        }

        OwnedAttempt? owned = await FindOwnedAttemptAsync(
            accountId,
            attemptId,
            cancellationToken);
        if (owned is null)
        {
            return new(ReadingProgressMutationStatus.NotFound);
        }
        ReadingAttempt attempt = owned.Attempt;
        if (attempt.Revision != request.ExpectedRevision)
        {
            return new(ReadingProgressMutationStatus.RevisionConflict);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        try
        {
            attempt.AppendProgress(unit, request.Value, request.OccurredAt ?? now, now);
            owned.Reading.RecordActivity(now);
            return new(ReadingProgressMutationStatus.Staged, attempt.Revision);
        }
        catch (ArgumentException)
        {
            database.ChangeTracker.Clear();
            return new(ReadingProgressMutationStatus.Invalid);
        }
        catch (InvalidOperationException)
        {
            database.ChangeTracker.Clear();
            return new(ReadingProgressMutationStatus.StateConflict);
        }
    }

    private static ReadingResult MapStagedProgress(ReadingProgressMutationStatus status) =>
        status switch
        {
            ReadingProgressMutationStatus.Invalid => ReadingResult.Invalid,
            ReadingProgressMutationStatus.NotFound => ReadingResult.NotFound,
            ReadingProgressMutationStatus.RevisionConflict => ReadingResult.RevisionConflict,
            ReadingProgressMutationStatus.StateConflict => ReadingResult.StateConflict,
            _ => throw new InvalidOperationException("The staged reading progress result is invalid."),
        };

    // A reading that becomes finished may change what other modules own, for
    // example the list of books to read; all of it is saved together.
    private async Task SaveAttemptAsync(
        ReadingRecord reading,
        ReadingAttempt attempt,
        bool wasCompleted,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (wasCompleted || attempt.Status != ReadingAttemptStatus.Completed)
        {
            await database.SaveChangesAsync(cancellationToken);
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            cancellationToken);
        var completed = new ReadingCompleted(
            reading.AccountId,
            reading.WorkId,
            attempt.Id,
            now);
        foreach (IReadingCompletionHandler handler in completionHandlers)
        {
            await handler.StageAsync(completed, cancellationToken);
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<bool> CanAccessTargetAsync(
        Guid accountId,
        StartReadingRequest request,
        CatalogReadingTarget target,
        CancellationToken cancellationToken)
    {
        if (target.LibraryId is not Guid libraryId)
        {
            return request.CopyId is null;
        }
        return await libraryAccess.CanAccessAsync(
            new LibraryReadingAccessQuery(
                accountId,
                libraryId,
                request.TargetId,
                request.CopyId),
            cancellationToken);
    }

    private Task<OwnedAttempt?> FindOwnedAttemptAsync(
        Guid accountId,
        Guid attemptId,
        CancellationToken cancellationToken) =>
        (from attempt in database.Set<ReadingAttempt>()
         join reading in database.Set<ReadingRecord>()
             on attempt.ReadingId equals reading.Id
         where attempt.Id == attemptId && reading.AccountId == accountId
         select new OwnedAttempt(attempt, reading))
        .SingleOrDefaultAsync(cancellationToken);

    private async Task<ReadingDetailResponse?> ReadDetailAsync(
        Guid accountId,
        Guid readingId,
        CancellationToken cancellationToken)
    {
        ReadingDetailRow? reading = await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(candidate =>
                candidate.Id == readingId &&
                candidate.AccountId == accountId)
            .Select(candidate => new ReadingDetailRow(
                candidate.Id,
                candidate.WorkId,
                candidate.TitleSnapshot,
                candidate.CreatedAt,
                candidate.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        if (reading is null)
        {
            return null;
        }

        List<ReadingAttemptRow> attempts = await database.Set<ReadingAttempt>()
            .AsNoTracking()
            .Where(attempt => attempt.ReadingId == readingId)
            .OrderByDescending(attempt =>
                attempt.TrashedAt == null &&
                (attempt.Status == ReadingAttemptStatus.Reading ||
                 attempt.Status == ReadingAttemptStatus.Paused))
            .ThenByDescending(attempt => attempt.CreatedAt)
            .ThenByDescending(attempt => attempt.Id)
            .Take(MaximumAttemptHistory + 1)
            .Select(attempt => ReadingAttemptRow.From(attempt))
            .ToListAsync(cancellationToken);
        bool truncated = attempts.Count > MaximumAttemptHistory;
        if (truncated)
        {
            attempts.RemoveAt(attempts.Count - 1);
        }

        Guid[] attemptIds = [.. attempts.Select(attempt => attempt.Id)];
        List<ProgressRow> progressRows = await database.Set<ProgressObservation>()
            .AsNoTracking()
            .Where(progress => attemptIds.Contains(progress.AttemptId))
            .OrderByDescending(progress => progress.RecordedAt)
            .ThenByDescending(progress => progress.Id)
            .Take(MaximumProgressHistory + 1)
            .Select(progress => ProgressRow.From(progress))
            .ToListAsync(cancellationToken);
        bool progressTruncated = progressRows.Count > MaximumProgressHistory;
        if (progressTruncated)
        {
            progressRows.RemoveAt(progressRows.Count - 1);
        }
        ILookup<Guid, ProgressRow> progressByAttempt = progressRows
            .ToLookup(progress => progress.AttemptId);

        IReadOnlyList<ReadingAttemptResponse> responses = [.. attempts.Select(attempt =>
        {
            IReadOnlyList<ReadingProgressResponse> progress = [.. progressByAttempt[attempt.Id]
                .OrderByDescending(item => item.RecordedAt)
                .ThenByDescending(item => item.Id)
                .Select(ToProgressResponse)];
            return ToAttemptResponse(
                attempt,
                progress.Count == 0 ? null : progress[0],
                progress,
                progressTruncated);
        })];
        Guid? preferredCopyId = attempts
            .FirstOrDefault(attempt => attempt.TrashedAt == null && attempt.CopyId is not null)
            ?.CopyId;
        IReadOnlyDictionary<Guid, ReadingBookLocation> books = await bookLocator.LocateAsync(
            accountId,
            [new ReadingBookCandidate(reading.WorkId, preferredCopyId)],
            cancellationToken);
        IReadOnlyDictionary<Guid, WorkRatingResponse> ratingByWork = await ratings.ReadAsync(
            accountId,
            [reading.WorkId],
            cancellationToken);
        return new ReadingDetailResponse(
            reading.Id,
            reading.WorkId,
            CurrentTitle(
                books.GetValueOrDefault(reading.WorkId),
                await titles.ReadBooksAsync(books.Values, cancellationToken)) ?? reading.Title,
            reading.CreatedAt,
            reading.UpdatedAt,
            responses,
            truncated,
            ToBookResponse(
                books.GetValueOrDefault(reading.WorkId),
                await ReadLooksAsync(books.Values, cancellationToken)),
            ratingByWork.GetValueOrDefault(reading.WorkId));
    }

    private Task<IReadOnlyDictionary<LibraryBookKey, LibraryBookLook>> ReadLooksAsync(
        IEnumerable<ReadingBookLocation> locations,
        CancellationToken cancellationToken) =>
        bookLooks.ReadAsync(
            [.. locations.Select(location => new LibraryBookKey(location.LibraryId, location.CatalogEntryId)).Distinct()],
            cancellationToken);

    private static string? CurrentTitle(
        ReadingBookLocation? location,
        IReadOnlyDictionary<Guid, CatalogBookProjection> named) =>
        location is null ? null : named.GetValueOrDefault(location.CatalogEntryId)?.PrintedTitle;

    private static ReadingBookResponse? ToBookResponse(
        ReadingBookLocation? location,
        IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks) =>
        location is null
            ? null
            : new ReadingBookResponse(
                location.LibraryId,
                location.CopyId,
                location.CatalogEntryId,
                looks.GetValueOrDefault(new LibraryBookKey(location.LibraryId, location.CatalogEntryId))?.CoverDesign);

    private async Task<ReadingAttemptResponse?> ReadOwnedAttemptAsync(
        Guid accountId,
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        ReadingAttemptRow? attempt = await (
            from candidate in database.Set<ReadingAttempt>().AsNoTracking()
            join reading in database.Set<ReadingRecord>().AsNoTracking()
                on candidate.ReadingId equals reading.Id
            where candidate.Id == attemptId && reading.AccountId == accountId
            select ReadingAttemptRow.From(candidate))
            .SingleOrDefaultAsync(cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        List<ReadingProgressResponse> progress = await database.Set<ProgressObservation>()
            .AsNoTracking()
            .Where(item => item.AttemptId == attemptId)
            .OrderByDescending(item => item.RecordedAt)
            .ThenByDescending(item => item.Id)
            .Take(MaximumProgressHistory)
            .Select(item => new ReadingProgressResponse(
                item.Id,
                item.Ordinal,
                item.Unit.ToString(),
                item.Value,
                item.OccurredAt,
                item.RecordedAt))
            .ToListAsync(cancellationToken);
        return ToAttemptResponse(
            attempt,
            progress.Count == 0 ? null : progress[0],
            progress,
            false);
    }

    private Task<Dictionary<Guid, ReadingProgressResponse>> ReadLatestProgressAsync(
        IEnumerable<Guid> attemptIds,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. attemptIds];
        return database.Set<ProgressObservation>()
            .AsNoTracking()
            .Where(progress => ids.Contains(progress.AttemptId))
            .GroupBy(progress => progress.AttemptId)
            .Select(group => group
                .OrderByDescending(progress => progress.RecordedAt)
                .ThenByDescending(progress => progress.Id)
                .Select(progress => new
                {
                    progress.AttemptId,
                    Response = new ReadingProgressResponse(
                        progress.Id,
                        progress.Ordinal,
                        progress.Unit.ToString(),
                        progress.Value,
                        progress.OccurredAt,
                        progress.RecordedAt),
                })
                .First())
            .ToDictionaryAsync(item => item.AttemptId, item => item.Response, cancellationToken);
    }

    private static bool TryParseTarget(
        StartReadingRequest request,
        out CatalogReadingTargetQuery? query)
    {
        query = null;
        if (request.TargetId == Guid.Empty ||
            !Enum.TryParse(request.TargetKind, ignoreCase: true, out CatalogReadingTargetKind kind))
        {
            return false;
        }
        query = new CatalogReadingTargetQuery(kind, request.TargetId);
        return true;
    }

    private static bool TryParseWorkIds(string? value, out Guid[] workIds)
    {
        workIds = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        string[] parts = value.Split(',', StringSplitOptions.None);
        if (parts.Length is < 1 or > 50)
        {
            return false;
        }
        var parsed = new HashSet<Guid>();
        foreach (string part in parts)
        {
            if (!Guid.TryParseExact(part, "D", out Guid workId) ||
                workId == Guid.Empty ||
                !parsed.Add(workId))
            {
                return false;
            }
        }
        workIds = [.. parsed];
        return true;
    }

    private static bool TryParseStatus(string value, out ReadingAttemptStatus status) =>
        Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        };

    private static ReadingAttemptResponse ToAttemptResponse(
        ReadingAttemptRow attempt,
        ReadingProgressResponse? latest,
        IReadOnlyList<ReadingProgressResponse> progress,
        bool isProgressTruncated) =>
        new(
            attempt.Id,
            attempt.EditionId,
            attempt.CopyId,
            attempt.Status,
            attempt.StartedOn,
            attempt.FinishedOn,
            attempt.TrashedAt,
            attempt.Revision,
            attempt.CreatedAt,
            attempt.UpdatedAt,
            latest,
            progress,
            isProgressTruncated,
            attempt.FinishedYear);

    private static ReadingProgressResponse ToProgressResponse(ProgressRow progress) =>
        new(
            progress.Id,
            progress.Ordinal,
            progress.Unit,
            progress.Value,
            progress.OccurredAt,
            progress.RecordedAt);

    private sealed record ReadingListRow(
        Guid Id,
        Guid WorkId,
        string Title,
        DateTimeOffset ActivityAt,
        bool IsOpen);

    private sealed record ReadingDetailRow(
        Guid Id,
        Guid WorkId,
        string Title,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    private sealed record ReadingAttemptRow(
        Guid Id,
        Guid ReadingId,
        Guid? EditionId,
        Guid? CopyId,
        string Status,
        DateOnly? StartedOn,
        DateOnly? FinishedOn,
        int? FinishedYear,
        DateTimeOffset? TrashedAt,
        long Revision,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt)
    {
        internal static ReadingAttemptRow From(ReadingAttempt attempt) =>
            new(
                attempt.Id,
                attempt.ReadingId,
                attempt.EditionId,
                attempt.CopyId,
                attempt.Status.ToString(),
                attempt.StartedOn,
                attempt.FinishedOn,
                attempt.FinishedYear,
                attempt.TrashedAt,
                attempt.Revision,
                attempt.CreatedAt,
                attempt.UpdatedAt);
    }

    private sealed record ReadingFinishRow(
        Guid ReadingId,
        DateOnly? FinishedOn,
        int? FinishedYear);

    private sealed record ProgressRow(
        Guid Id,
        Guid AttemptId,
        long Ordinal,
        string Unit,
        decimal Value,
        DateTimeOffset OccurredAt,
        DateTimeOffset RecordedAt)
    {
        internal static ProgressRow From(ProgressObservation progress) =>
            new(
                progress.Id,
                progress.AttemptId,
                progress.Ordinal,
                progress.Unit.ToString(),
                progress.Value,
                progress.OccurredAt,
                progress.RecordedAt);
    }

    private sealed record OwnedAttempt(
        ReadingAttempt Attempt,
        ReadingRecord Reading);
}

internal sealed record ReadingResult(
    ReadingResultStatus Status,
    ReadingDetailResponse? Detail = null,
    ReadingAttemptResponse? Attempt = null,
    ReadingListResponse? List = null,
    ReadingStateListResponse? States = null)
{
    internal static ReadingResult Invalid { get; } = new(ReadingResultStatus.Invalid);
    internal static ReadingResult NotFound { get; } = new(ReadingResultStatus.NotFound);
    internal static ReadingResult RevisionConflict { get; } = new(ReadingResultStatus.RevisionConflict);
    internal static ReadingResult StateConflict { get; } = new(ReadingResultStatus.StateConflict);
    internal static ReadingResult Created(ReadingDetailResponse detail) => new(ReadingResultStatus.Created, detail);
    internal static ReadingResult Existing(ReadingDetailResponse detail) => new(ReadingResultStatus.Existing, detail);
    internal static ReadingResult Found(ReadingDetailResponse detail) => new(ReadingResultStatus.Found, detail);
    internal static ReadingResult Updated(ReadingAttemptResponse attempt) => new(ReadingResultStatus.Updated, Attempt: attempt);
    internal static ReadingResult Listed(ReadingListResponse list) => new(ReadingResultStatus.Listed, List: list);
    internal static ReadingResult StatesListed(ReadingStateListResponse states) =>
        new(ReadingResultStatus.Listed, States: states);
}

internal enum ReadingResultStatus
{
    Created,
    Existing,
    Found,
    Listed,
    Updated,
    Invalid,
    NotFound,
    RevisionConflict,
    StateConflict,
}
