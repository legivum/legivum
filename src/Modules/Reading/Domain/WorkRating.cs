namespace Legivum.Modules.Reading.Domain;

/// <summary>
/// One account's rating of one work, counted in quarter stars. It is independent
/// of the reading history, so a book can be rated without being marked as read.
/// </summary>
internal sealed class WorkRating
{
    internal const short MinimumQuarterStars = 1;
    internal const short MaximumQuarterStars = 20;

    private WorkRating()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal Guid WorkId { get; private set; }
    internal short QuarterStars { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static WorkRating Create(
        Guid accountId,
        Guid workId,
        short quarterStars,
        DateTimeOffset now)
    {
        if (accountId == Guid.Empty || workId == Guid.Empty)
        {
            throw new ArgumentException("Rating identity is invalid.");
        }
        EnsureQuarterStars(quarterStars);
        EnsureUtc(now);
        return new WorkRating
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            WorkId = workId,
            QuarterStars = quarterStars,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void Change(short quarterStars, DateTimeOffset now)
    {
        EnsureQuarterStars(quarterStars);
        EnsureUtc(now);
        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        if (QuarterStars == quarterStars)
        {
            return;
        }
        QuarterStars = quarterStars;
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

    /// <summary>Accepts a quarter star to five stars in steps of a quarter.</summary>
    internal static bool TryParseStars(decimal stars, out short quarterStars)
    {
        quarterStars = 0;
        // The range comes first: multiplying an arbitrary decimal can overflow.
        if (stars is < 0.25m or > 5m)
        {
            return false;
        }
        decimal quarters = stars * 4m;
        if (quarters != decimal.Truncate(quarters))
        {
            return false;
        }
        quarterStars = (short)quarters;
        return true;
    }

    internal static decimal ToStars(short quarterStars) => quarterStars / 4m;

    private static void EnsureQuarterStars(short quarterStars)
    {
        if (quarterStars is < MinimumQuarterStars or > MaximumQuarterStars)
        {
            throw new ArgumentOutOfRangeException(nameof(quarterStars));
        }
    }

    private static void EnsureUtc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Rating timestamp must use UTC.", nameof(value));
        }
    }
}
