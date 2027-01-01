namespace Legivum.Modules.Reading.Domain;

internal sealed class ReadingRecord
{
    private readonly List<ReadingAttempt> attempts = [];

    private ReadingRecord()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal Guid WorkId { get; private set; }
    internal string TitleSnapshot { get; private set; } = string.Empty;
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal IReadOnlyCollection<ReadingAttempt> Attempts => attempts;

    internal static ReadingRecord Create(
        Guid accountId,
        Guid workId,
        string titleSnapshot,
        DateTimeOffset now,
        Guid? id = null)
    {
        EnsureOptionalIdentity(id, nameof(id));
        EnsureIdentity(accountId, nameof(accountId));
        EnsureIdentity(workId, nameof(workId));
        EnsureUtc(now, nameof(now));

        return new ReadingRecord
        {
            Id = id ?? Guid.CreateVersion7(),
            AccountId = accountId,
            WorkId = workId,
            TitleSnapshot = ReadingText.RequiredSingleLine(
                titleSnapshot,
                500,
                nameof(titleSnapshot)),
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal ReadingAttempt StartAttempt(
        Guid? editionId,
        Guid? copyId,
        DateOnly? startedOn,
        DateTimeOffset now,
        Guid? attemptId = null) =>
        AddAttempt(
            editionId,
            copyId,
            startedOn ?? DateOnly.FromDateTime(now.UtcDateTime),
            now,
            attemptId);

    // A book the reader is in, by a list that does not say since when.
    internal ReadingAttempt RecordOpen(Guid? editionId, Guid? copyId, DateTimeOffset now) =>
        AddAttempt(editionId, copyId, startedOn: null, now);

    private ReadingAttempt AddAttempt(
        Guid? editionId,
        Guid? copyId,
        DateOnly? startedOn,
        DateTimeOffset now,
        Guid? attemptId = null)
    {
        EnsureUtcAfterCurrent(now);
        EnsureOptionalIdentity(attemptId, nameof(attemptId));
        EnsureOptionalIdentity(editionId, nameof(editionId));
        EnsureOptionalIdentity(copyId, nameof(copyId));
        if (attempts.Any(attempt => attempt.IsOpen))
        {
            throw new InvalidOperationException("The reading already has an open attempt.");
        }
        if (startedOn is not null && startedOn > DateOnly.FromDateTime(now.UtcDateTime))
        {
            throw new ArgumentOutOfRangeException(nameof(startedOn));
        }

        ReadingAttempt attempt = ReadingAttempt.Start(
            Id,
            editionId,
            copyId,
            startedOn,
            now,
            attemptId);
        attempts.Add(attempt);
        UpdatedAt = now;
        return attempt;
    }

    // A book finished or set aside earlier, without the dates the reader did
    // not give.
    internal ReadingAttempt RecordEnded(
        ReadingAttemptStatus status,
        Guid? editionId,
        Guid? copyId,
        DateOnly? startedOn,
        DateOnly? finishedOn,
        int? finishedYear,
        DateTimeOffset now,
        Guid? attemptId = null)
    {
        ReadingAttempt attempt = AddAttempt(editionId, copyId, startedOn, now, attemptId);
        attempt.RecordEnded(status, finishedOn, finishedYear, now);
        return attempt;
    }

    internal void RecordActivity(DateTimeOffset now)
    {
        EnsureUtcAfterCurrent(now);
        UpdatedAt = now;
    }

    // For a reading copied from elsewhere, whose parts were all recorded just now.
    internal void RestoreTimes(DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        EnsureUtc(createdAt, nameof(createdAt));
        EnsureUtc(updatedAt, nameof(updatedAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(updatedAt, createdAt);
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    private void EnsureUtcAfterCurrent(DateTimeOffset now)
    {
        EnsureUtc(now, nameof(now));
        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
    }

    private static void EnsureIdentity(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Reading identity is invalid.", parameterName);
        }
    }

    private static void EnsureOptionalIdentity(Guid? value, string parameterName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("Reading identity is invalid.", parameterName);
        }
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Reading timestamp must use UTC.", parameterName);
        }
    }
}
