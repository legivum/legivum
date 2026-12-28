using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Reading.Features;

internal sealed class WorkRatingService(
    LegivumDbContext database,
    ILibraryReadingBookLocator bookLocator,
    TimeProvider timeProvider)
{
    internal async Task<WorkRatingResult> SetAsync(
        Guid accountId,
        Guid workId,
        SetWorkRatingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (workId == Guid.Empty ||
            request.ExpectedRevision < 1 ||
            !WorkRating.TryParseStars(request.Stars, out short quarterStars))
        {
            return WorkRatingResult.Invalid;
        }

        WorkRating? rating = await FindOwnedAsync(accountId, workId, cancellationToken);
        if (rating is null &&
            !await CanRateAsync(accountId, workId, cancellationToken))
        {
            return WorkRatingResult.NotFound;
        }
        // The rating the reader asked for is already there, so a repeated
        // request succeeds whatever revision it still carries.
        if (rating?.QuarterStars == quarterStars)
        {
            return WorkRatingResult.Saved(ToResponse(rating));
        }
        if (rating?.Revision != request.ExpectedRevision)
        {
            return WorkRatingResult.RevisionConflict;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (rating is null)
        {
            rating = WorkRating.Create(accountId, workId, quarterStars, now);
            database.Add(rating);
        }
        else
        {
            rating.Change(quarterStars, now);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsConcurrentChange(exception))
        {
            database.ChangeTracker.Clear();
            WorkRating? winner = await FindOwnedAsync(accountId, workId, cancellationToken);
            return winner?.QuarterStars == quarterStars
                ? WorkRatingResult.Saved(ToResponse(winner))
                : WorkRatingResult.RevisionConflict;
        }
        return WorkRatingResult.Saved(ToResponse(rating));
    }

    // Removing says the same whether the rating is already gone or the work is
    // unknown, so it reveals nothing about books of other accounts.
    internal async Task<WorkRatingResult> RemoveAsync(
        Guid accountId,
        Guid workId,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        if (workId == Guid.Empty || expectedRevision < 1)
        {
            return WorkRatingResult.Invalid;
        }
        WorkRating? rating = await FindOwnedAsync(accountId, workId, cancellationToken);
        if (rating is null)
        {
            return WorkRatingResult.Removed;
        }
        if (rating.Revision != expectedRevision)
        {
            return WorkRatingResult.RevisionConflict;
        }

        database.Remove(rating);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return await FindOwnedAsync(accountId, workId, cancellationToken) is null
                ? WorkRatingResult.Removed
                : WorkRatingResult.RevisionConflict;
        }
        return WorkRatingResult.Removed;
    }

    internal async Task<IReadOnlyDictionary<Guid, WorkRatingResponse>> ReadAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> workIds,
        CancellationToken cancellationToken)
    {
        if (workIds.Count == 0)
        {
            return new Dictionary<Guid, WorkRatingResponse>();
        }
        return await database.Set<WorkRating>()
            .AsNoTracking()
            .Where(rating =>
                rating.AccountId == accountId &&
                workIds.Contains(rating.WorkId))
            .ToDictionaryAsync(rating => rating.WorkId, ToResponse, cancellationToken);
    }

    // The reader's own history is enough, as it outlives the copy; otherwise
    // one of the reader's libraries must hold the work.
    private async Task<bool> CanRateAsync(
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken)
    {
        if (await database.Set<ReadingRecord>().AsNoTracking().AnyAsync(
            reading => reading.AccountId == accountId && reading.WorkId == workId,
            cancellationToken))
        {
            return true;
        }
        IReadOnlyDictionary<Guid, ReadingBookLocation> books = await bookLocator.LocateAsync(
            accountId,
            [new ReadingBookCandidate(workId, null)],
            cancellationToken);
        return books.ContainsKey(workId);
    }

    private Task<WorkRating?> FindOwnedAsync(
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken) =>
        database.Set<WorkRating>().SingleOrDefaultAsync(
            rating => rating.AccountId == accountId && rating.WorkId == workId,
            cancellationToken);

    private static WorkRatingResponse ToResponse(WorkRating rating) =>
        new(WorkRating.ToStars(rating.QuarterStars), rating.Revision, rating.UpdatedAt);

    private static bool IsConcurrentChange(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException ||
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        };
}

internal sealed record WorkRatingResult(
    WorkRatingResultStatus Status,
    WorkRatingResponse? Rating = null)
{
    internal static WorkRatingResult Invalid { get; } = new(WorkRatingResultStatus.Invalid);
    internal static WorkRatingResult NotFound { get; } = new(WorkRatingResultStatus.NotFound);
    internal static WorkRatingResult RevisionConflict { get; } = new(WorkRatingResultStatus.RevisionConflict);
    internal static WorkRatingResult Removed { get; } = new(WorkRatingResultStatus.Removed);
    internal static WorkRatingResult Saved(WorkRatingResponse rating) => new(WorkRatingResultStatus.Saved, rating);
}

internal enum WorkRatingResultStatus
{
    Saved,
    Removed,
    Invalid,
    NotFound,
    RevisionConflict,
}
