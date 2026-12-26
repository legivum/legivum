namespace Legivum.Modules.Reading.Domain;

/// <summary>
/// One account's rating of one work, counted in half stars. It is independent
/// of the reading history, so a book can be rated without being marked as read.
/// </summary>
internal sealed class WorkRating
{
    internal const short MinimumHalfStars = 1;
    internal const short MaximumHalfStars = 10;

    private WorkRating()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal Guid WorkId { get; private set; }
    internal short HalfStars { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static WorkRating Create(
        Guid accountId,
        Guid workId,
        short halfStars,
        DateTimeOffset now)
    {
        if (accountId == Guid.Empty || workId == Guid.Empty)
        {
            throw new ArgumentException("Rating identity is invalid.");
        }
        EnsureHalfStars(halfStars);
        EnsureUtc(now);
        return new WorkRating
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            WorkId = workId,
            HalfStars = halfStars,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void Change(short halfStars, DateTimeOffset now)
    {
        EnsureHalfStars(halfStars);
        EnsureUtc(now);
        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        if (HalfStars == halfStars)
        {
            return;
        }
        HalfStars = halfStars;
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

    /// <summary>Accepts half a star to five stars in steps of a half.</summary>
    internal static bool TryParseStars(decimal stars, out short halfStars)
    {
        halfStars = 0;
        // The range comes first: doubling an arbitrary decimal can overflow.
        if (stars is < 0.5m or > 5m)
        {
            return false;
        }
        decimal doubled = stars * 2m;
        if (doubled != decimal.Truncate(doubled))
        {
            return false;
        }
        halfStars = (short)doubled;
        return true;
    }

    internal static decimal ToStars(short halfStars) => halfStars / 2m;

    private static void EnsureHalfStars(short halfStars)
    {
        if (halfStars is < MinimumHalfStars or > MaximumHalfStars)
        {
            throw new ArgumentOutOfRangeException(nameof(halfStars));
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
