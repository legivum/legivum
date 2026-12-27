namespace Legivum.Modules.Planning.Domain;

/// <summary>
/// What one account wants to reach in one period. How far it got is never kept
/// here: it is counted from the readings each time, so correcting a reading
/// corrects the goal.
/// </summary>
internal sealed class ReadingGoal
{
    internal const int MinimumTarget = 1;
    internal const int MaximumTarget = 1_000;
    internal const int EarliestYear = 1900;

    private ReadingGoal()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal ReadingGoalMetric Metric { get; private set; }
    internal ReadingGoalPeriod Period { get; private set; }
    internal int Year { get; private set; }
    internal int Target { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static ReadingGoal CreateYearlyBooks(
        Guid accountId,
        int year,
        int target,
        DateTimeOffset now)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Goal identity is invalid.", nameof(accountId));
        }
        if (!IsValidYear(year, now))
        {
            throw new ArgumentOutOfRangeException(nameof(year));
        }
        EnsureTarget(target);
        EnsureUtc(now);
        return new ReadingGoal
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            Metric = ReadingGoalMetric.FinishedBooks,
            Period = ReadingGoalPeriod.Year,
            Year = year,
            Target = target,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void ChangeTarget(int target, DateTimeOffset now)
    {
        EnsureTarget(target);
        EnsureUtc(now);
        if (Target == target)
        {
            return;
        }
        Target = target;
        Revision = checked(Revision + 1);
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }

    // Up to the next year: a goal for the new year is set before it begins. The
    // reader's own year may already have changed where UTC's has not.
    internal static bool IsValidYear(int year, DateTimeOffset now) =>
        year >= EarliestYear && year <= now.UtcDateTime.AddDays(1).Year + 1;

    internal static bool IsValidTarget(int target) =>
        target is >= MinimumTarget and <= MaximumTarget;

    private static void EnsureTarget(int target)
    {
        if (!IsValidTarget(target))
        {
            throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    private static void EnsureUtc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Goal timestamp must use UTC.", nameof(value));
        }
    }
}

internal enum ReadingGoalMetric
{
    FinishedBooks = 1,
}

internal enum ReadingGoalPeriod
{
    Year = 1,
}
