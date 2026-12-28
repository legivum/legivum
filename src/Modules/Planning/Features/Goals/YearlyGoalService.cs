using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Legivum.Modules.Reading.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Planning.Features.Goals;

internal sealed class YearlyGoalService(
    LegivumDbContext database,
    IFinishedReadingCounter finishedReadings,
    TimeProvider timeProvider) : IAccountGoalReader
{
    internal async Task<YearlyGoalResult> ReadAsync(
        Guid accountId,
        int year,
        CancellationToken cancellationToken) =>
        ReadingGoal.IsValidYear(year, timeProvider.GetUtcNow())
            ? await DescribeAsync(
                accountId,
                year,
                await FindOwnedAsync(accountId, year, cancellationToken),
                cancellationToken)
            : YearlyGoalResult.Invalid;

    async Task<YearlyGoalResponse?> IAccountGoalReader.ReadAsync(
        Guid accountId,
        int? year,
        CancellationToken cancellationToken) =>
        (await ReadAsync(accountId, year ?? timeProvider.GetUtcNow().Year, cancellationToken)).Goal;

    internal async Task<YearlyGoalResult> SetAsync(
        Guid accountId,
        int year,
        SetYearlyGoalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!ReadingGoal.IsValidYear(year, now) ||
            !ReadingGoal.IsValidTarget(request.TargetBooks) ||
            request.ExpectedRevision < 1)
        {
            return YearlyGoalResult.Invalid;
        }

        ReadingGoal? goal = await FindOwnedAsync(accountId, year, cancellationToken);
        // The goal the reader asked for is already there, so a repeated request
        // succeeds whatever revision it still carries.
        if (goal?.Target == request.TargetBooks)
        {
            return await DescribeAsync(accountId, year, goal, cancellationToken);
        }
        if (goal?.Revision != request.ExpectedRevision)
        {
            return YearlyGoalResult.RevisionConflict;
        }
        if (goal is null)
        {
            goal = ReadingGoal.CreateYearlyBooks(accountId, year, request.TargetBooks, now);
            database.Add(goal);
        }
        else
        {
            goal.ChangeTarget(request.TargetBooks, now);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsConcurrentChange(exception))
        {
            database.ChangeTracker.Clear();
            goal = await FindOwnedAsync(accountId, year, cancellationToken);
            if (goal?.Target != request.TargetBooks)
            {
                return YearlyGoalResult.RevisionConflict;
            }
        }
        return await DescribeAsync(accountId, year, goal, cancellationToken);
    }

    internal async Task<YearlyGoalResult> RemoveAsync(
        Guid accountId,
        int year,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        if (!ReadingGoal.IsValidYear(year, timeProvider.GetUtcNow()) || expectedRevision < 1)
        {
            return YearlyGoalResult.Invalid;
        }
        ReadingGoal? goal = await FindOwnedAsync(accountId, year, cancellationToken);
        if (goal is null)
        {
            return YearlyGoalResult.Removed;
        }
        if (goal.Revision != expectedRevision)
        {
            return YearlyGoalResult.RevisionConflict;
        }
        database.Remove(goal);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return await FindOwnedAsync(accountId, year, cancellationToken) is null
                ? YearlyGoalResult.Removed
                : YearlyGoalResult.RevisionConflict;
        }
        return YearlyGoalResult.Removed;
    }

    private async Task<YearlyGoalResult> DescribeAsync(
        Guid accountId,
        int year,
        ReadingGoal? goal,
        CancellationToken cancellationToken) =>
        YearlyGoalResult.Found(new YearlyGoalResponse(
            year,
            goal?.Target,
            await finishedReadings.CountInYearAsync(accountId, year, cancellationToken),
            goal?.Revision));

    private Task<ReadingGoal?> FindOwnedAsync(
        Guid accountId,
        int year,
        CancellationToken cancellationToken) =>
        database.Set<ReadingGoal>().SingleOrDefaultAsync(
            goal =>
                goal.AccountId == accountId &&
                goal.Metric == ReadingGoalMetric.FinishedBooks &&
                goal.Period == ReadingGoalPeriod.Year &&
                goal.Year == year,
            cancellationToken);

    private static bool IsConcurrentChange(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException ||
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        };
}

internal sealed record YearlyGoalResult(
    YearlyGoalStatus Status,
    YearlyGoalResponse? Goal = null)
{
    internal static YearlyGoalResult Invalid { get; } = new(YearlyGoalStatus.Invalid);
    internal static YearlyGoalResult RevisionConflict { get; } = new(YearlyGoalStatus.RevisionConflict);
    internal static YearlyGoalResult Removed { get; } = new(YearlyGoalStatus.Removed);
    internal static YearlyGoalResult Found(YearlyGoalResponse goal) => new(YearlyGoalStatus.Found, goal);
}

internal enum YearlyGoalStatus
{
    Found,
    Removed,
    Invalid,
    RevisionConflict,
}
