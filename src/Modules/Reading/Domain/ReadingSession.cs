namespace Legivum.Modules.Reading.Domain;

internal sealed class ReadingSession
{
    private ReadingSession()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal Guid? ReadingId { get; private set; }
    internal DateTimeOffset StartedAt { get; private set; }
    internal DateTimeOffset? EndedAt { get; private set; }
    internal string TimeZoneId { get; private set; } = string.Empty;
    internal short UtcOffsetMinutes { get; private set; }
    internal string? Note { get; private set; }
    internal ReadingSessionSource Source { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal bool IsActive => EndedAt is null;

    internal static ReadingSession Start(
        Guid accountId,
        Guid? readingId,
        DateTimeOffset startedAt,
        string timeZoneId,
        short utcOffsetMinutes,
        string? note)
    {
        if (accountId == Guid.Empty || readingId == Guid.Empty)
        {
            throw new ArgumentException("Reading session identity is invalid.");
        }
        EnsureUtc(startedAt, nameof(startedAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(utcOffsetMinutes, (short)-840);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(utcOffsetMinutes, (short)840);
        string canonicalTimeZoneId = ReadingText.RequiredSingleLine(
            timeZoneId,
            100,
            nameof(timeZoneId));
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(canonicalTimeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new ArgumentException("Reading session time zone is invalid.", nameof(timeZoneId), exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new ArgumentException("Reading session time zone is invalid.", nameof(timeZoneId), exception);
        }
        if ((short)timeZone.GetUtcOffset(startedAt).TotalMinutes != utcOffsetMinutes)
        {
            throw new ArgumentException("Reading session UTC offset is invalid.", nameof(utcOffsetMinutes));
        }

        return new ReadingSession
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            ReadingId = readingId,
            StartedAt = startedAt,
            TimeZoneId = canonicalTimeZoneId,
            UtcOffsetMinutes = utcOffsetMinutes,
            Note = ReadingText.OptionalPlainText(note, 2_000, nameof(note)),
            Source = ReadingSessionSource.Web,
            Revision = 1,
            CreatedAt = startedAt,
            UpdatedAt = startedAt,
        };
    }

    internal void Stop(DateTimeOffset endedAt, string? note)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("The reading session has already stopped.");
        }
        EnsureUtc(endedAt, nameof(endedAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(endedAt, StartedAt);

        EndedAt = endedAt;
        Note = ReadingText.OptionalPlainText(note, 2_000, nameof(note));
        Revision = checked(Revision + 1);
        UpdatedAt = endedAt;
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Reading session timestamp must use UTC.", parameterName);
        }
    }
}

internal enum ReadingSessionSource
{
    Web,
}
