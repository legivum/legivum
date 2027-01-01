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
    // False when only the day and the duration are known; the start then stands
    // for the day, not for a time.
    internal bool TimesKnown { get; private set; } = true;
    internal DateTimeOffset? TrashedAt { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal bool IsActive => EndedAt is null;
    internal bool IsTrashed => TrashedAt is not null;

    internal static ReadingSession Start(
        Guid accountId,
        Guid? readingId,
        DateTimeOffset startedAt,
        string timeZoneId,
        short utcOffsetMinutes,
        string? note,
        DateTimeOffset now,
        Guid? id = null)
    {
        if (id == Guid.Empty || accountId == Guid.Empty || readingId == Guid.Empty)
        {
            throw new ArgumentException("Reading session identity is invalid.");
        }
        EnsureUtc(now, nameof(now));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startedAt, now);
        string canonicalTimeZoneId = CanonicalizeClock(startedAt, timeZoneId, utcOffsetMinutes);

        return new ReadingSession
        {
            Id = id ?? Guid.CreateVersion7(),
            AccountId = accountId,
            ReadingId = readingId,
            StartedAt = startedAt,
            TimeZoneId = canonicalTimeZoneId,
            UtcOffsetMinutes = utcOffsetMinutes,
            Note = ReadingText.OptionalPlainText(note, 2_000, nameof(note)),
            Source = ReadingSessionSource.Web,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    // A session the reader enters afterwards. The caller supplies the identity
    // so that repeating the request cannot create a second record.
    internal static ReadingSession Record(
        Guid id,
        Guid accountId,
        Guid? readingId,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        string timeZoneId,
        short utcOffsetMinutes,
        string? note,
        bool timesKnown,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || accountId == Guid.Empty || readingId == Guid.Empty)
        {
            throw new ArgumentException("Reading session identity is invalid.");
        }
        EnsureUtc(now, nameof(now));
        EnsurePastInterval(startedAt, endedAt, now);

        return new ReadingSession
        {
            Id = id,
            AccountId = accountId,
            ReadingId = readingId,
            StartedAt = startedAt,
            EndedAt = endedAt,
            TimeZoneId = CanonicalizeClock(startedAt, timeZoneId, utcOffsetMinutes),
            UtcOffsetMinutes = utcOffsetMinutes,
            Note = ReadingText.OptionalPlainText(note, 2_000, nameof(note)),
            Source = ReadingSessionSource.Manual,
            TimesKnown = timesKnown,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    // Replaces what the reader may correct; the source stays what it was.
    internal void Correct(
        Guid? readingId,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        string timeZoneId,
        short utcOffsetMinutes,
        string? note,
        bool timesKnown,
        DateTimeOffset now)
    {
        EnsureCompletedAndPresent();
        if (readingId == Guid.Empty)
        {
            throw new ArgumentException("Reading session identity is invalid.", nameof(readingId));
        }
        EnsureUtc(now, nameof(now));
        EnsurePastInterval(startedAt, endedAt, now);
        string canonicalTimeZoneId = CanonicalizeClock(startedAt, timeZoneId, utcOffsetMinutes);
        string? canonicalNote = ReadingText.OptionalPlainText(note, 2_000, nameof(note));

        ReadingId = readingId;
        StartedAt = startedAt;
        EndedAt = endedAt;
        TimeZoneId = canonicalTimeZoneId;
        UtcOffsetMinutes = utcOffsetMinutes;
        Note = canonicalNote;
        TimesKnown = timesKnown;
        Touch(now);
    }

    internal void MoveToTrash(DateTimeOffset now)
    {
        EnsureCompletedAndPresent();
        EnsureUtc(now, nameof(now));
        Touch(now);
        TrashedAt = UpdatedAt;
    }

    internal void Restore(DateTimeOffset now)
    {
        if (!IsTrashed)
        {
            throw new InvalidOperationException("The reading session is not in trash.");
        }
        EnsureUtc(now, nameof(now));
        TrashedAt = null;
        Touch(now);
    }

    private void EnsureCompletedAndPresent()
    {
        if (IsActive || IsTrashed)
        {
            throw new InvalidOperationException("Only a completed reading session can change.");
        }
    }

    // The clock may have moved back since the previous change.
    private void Touch(DateTimeOffset now)
    {
        Revision = checked(Revision + 1);
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }

    // Planned reading is not a session, so neither end may lie in the future.
    private static void EnsurePastInterval(
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        DateTimeOffset now)
    {
        EnsureUtc(startedAt, nameof(startedAt));
        EnsureUtc(endedAt, nameof(endedAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(endedAt, startedAt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endedAt, now);
    }

    private static string CanonicalizeClock(
        DateTimeOffset startedAt,
        string timeZoneId,
        short utcOffsetMinutes)
    {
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
        return canonicalTimeZoneId;
    }

    internal void Stop(DateTimeOffset endedAt, string? note, DateTimeOffset now)
    {
        if (!IsActive)
        {
            throw new InvalidOperationException("The reading session has already stopped.");
        }
        EnsurePastInterval(StartedAt, endedAt, now);

        EndedAt = endedAt;
        Note = ReadingText.OptionalPlainText(note, 2_000, nameof(note));
        Touch(now);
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
    Manual,
}
