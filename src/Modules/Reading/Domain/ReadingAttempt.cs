namespace Legivum.Modules.Reading.Domain;

internal sealed class ReadingAttempt
{
    internal const int EarliestFinishedYear = 1900;

    private readonly List<ProgressObservation> progress = [];

    private ReadingAttempt()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid ReadingId { get; private set; }
    internal Guid? EditionId { get; private set; }
    internal Guid? CopyId { get; private set; }
    internal ReadingAttemptStatus Status { get; private set; }
    internal DateOnly? StartedOn { get; private set; }
    // An ended reading has its finish date, only the year of it, or neither when
    // the reader does not remember.
    internal DateOnly? FinishedOn { get; private set; }
    internal int? FinishedYear { get; private set; }
    internal DateTimeOffset? TrashedAt { get; private set; }
    internal long Revision { get; private set; }
    internal long ProgressSequence { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal IReadOnlyCollection<ProgressObservation> Progress => progress;
    internal ProgressObservation? LatestProgress => progress.Count == 0 ? null : progress[^1];
    internal bool IsOpen => TrashedAt is null &&
        Status is ReadingAttemptStatus.Reading or ReadingAttemptStatus.Paused;
    internal bool IsTrashed => TrashedAt is not null;

    internal static ReadingAttempt Start(
        Guid readingId,
        Guid? editionId,
        Guid? copyId,
        DateOnly? startedOn,
        DateTimeOffset now,
        Guid? id = null)
    {
        if (readingId == Guid.Empty || editionId == Guid.Empty || copyId == Guid.Empty)
        {
            throw new ArgumentException("Reading attempt identity is invalid.");
        }
        EnsureUtc(now, nameof(now));
        if (startedOn is not null && startedOn > DateOnly.FromDateTime(now.UtcDateTime))
        {
            throw new ArgumentOutOfRangeException(nameof(startedOn));
        }

        return new ReadingAttempt
        {
            Id = id ?? Guid.CreateVersion7(),
            ReadingId = readingId,
            EditionId = editionId,
            CopyId = copyId,
            Status = ReadingAttemptStatus.Reading,
            StartedOn = startedOn,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal void ChangeStatus(
        ReadingAttemptStatus status,
        DateOnly? finishedOn,
        DateTimeOffset now)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }
        if (!IsOpen)
        {
            throw new InvalidOperationException("A terminal reading attempt cannot change status.");
        }
        EnsureUtcAfterCurrent(now);

        bool terminal = status is ReadingAttemptStatus.Completed or ReadingAttemptStatus.Abandoned;
        DateOnly? canonicalFinishedOn = terminal
            ? finishedOn ?? DateOnly.FromDateTime(now.UtcDateTime)
            : null;
        if (canonicalFinishedOn is not null &&
            (canonicalFinishedOn > DateOnly.FromDateTime(now.UtcDateTime) ||
             StartedOn is not null && canonicalFinishedOn < StartedOn))
        {
            throw new ArgumentOutOfRangeException(nameof(finishedOn));
        }

        if (Status == status && FinishedOn == canonicalFinishedOn)
        {
            return;
        }

        Status = status;
        FinishedOn = canonicalFinishedOn;
        FinishedYear = null;
        AdvanceRevision(now);
    }

    // For a book read before it was recorded here: nothing the reader did not
    // say is filled in.
    internal void RecordEnded(
        ReadingAttemptStatus status,
        DateOnly? finishedOn,
        int? finishedYear,
        DateTimeOffset now)
    {
        if (status is not (ReadingAttemptStatus.Completed or ReadingAttemptStatus.Abandoned))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }
        if (!IsOpen)
        {
            throw new InvalidOperationException("A terminal reading attempt cannot change status.");
        }
        EnsureUtcAfterCurrent(now);
        EnsureFinish(StartedOn, finishedOn, finishedYear, now);
        Status = status;
        FinishedOn = finishedOn;
        FinishedYear = finishedYear;
        AdvanceRevision(now);
    }

    internal void CorrectHistory(
        ReadingAttemptStatus status,
        DateOnly? startedOn,
        DateOnly? finishedOn,
        int? finishedYear,
        DateTimeOffset now)
    {
        if (IsTrashed || Status is not (ReadingAttemptStatus.Completed or ReadingAttemptStatus.Abandoned))
        {
            throw new InvalidOperationException("Only active history can be corrected.");
        }
        if (status is not (ReadingAttemptStatus.Completed or ReadingAttemptStatus.Abandoned))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }
        EnsureUtcAfterCurrent(now);
        EnsureFinish(startedOn, finishedOn, finishedYear, now);
        Status = status;
        StartedOn = startedOn;
        FinishedOn = finishedOn;
        FinishedYear = finishedYear;
        AdvanceRevision(now);
    }

    internal void Reopen(DateTimeOffset now)
    {
        if (IsTrashed || Status is not (ReadingAttemptStatus.Completed or ReadingAttemptStatus.Abandoned))
        {
            throw new InvalidOperationException("Only active history can be reopened.");
        }
        EnsureUtcAfterCurrent(now);
        Status = ReadingAttemptStatus.Paused;
        FinishedOn = null;
        FinishedYear = null;
        AdvanceRevision(now);
    }

    internal void MoveToTrash(DateTimeOffset now)
    {
        if (IsTrashed)
        {
            throw new InvalidOperationException("The reading attempt is already in trash.");
        }
        EnsureUtcAfterCurrent(now);
        TrashedAt = now;
        AdvanceRevision(now);
    }

    internal void Restore(DateTimeOffset now)
    {
        if (!IsTrashed)
        {
            throw new InvalidOperationException("The reading attempt is not in trash.");
        }
        EnsureUtcAfterCurrent(now);
        TrashedAt = null;
        AdvanceRevision(now);
    }

    internal ProgressObservation AppendProgress(
        ReadingProgressUnit unit,
        decimal value,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt)
    {
        if (IsTrashed)
        {
            throw new InvalidOperationException("Progress cannot be added to a trashed reading attempt.");
        }
        EnsureUtc(occurredAt, nameof(occurredAt));
        EnsureUtcAfterCurrent(recordedAt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(occurredAt, recordedAt);

        long nextOrdinal = checked(ProgressSequence + 1);
        ProgressObservation observation = ProgressObservation.Create(
            Id,
            nextOrdinal,
            unit,
            value,
            occurredAt,
            recordedAt);
        progress.Add(observation);
        ProgressSequence = nextOrdinal;
        AdvanceRevision(recordedAt);
        return observation;
    }

    private static void EnsureFinish(
        DateOnly? startedOn,
        DateOnly? finishedOn,
        int? finishedYear,
        DateTimeOffset now)
    {
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        if (startedOn > today || finishedOn > today || startedOn > finishedOn)
        {
            throw new ArgumentOutOfRangeException(nameof(finishedOn));
        }
        if (finishedYear is not null &&
            (finishedOn is not null ||
             finishedYear < EarliestFinishedYear ||
             finishedYear > today.Year ||
             startedOn?.Year > finishedYear))
        {
            throw new ArgumentOutOfRangeException(nameof(finishedYear));
        }
    }

    private void EnsureUtcAfterCurrent(DateTimeOffset now)
    {
        EnsureUtc(now, nameof(now));
        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
    }

    private void AdvanceRevision(DateTimeOffset now)
    {
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Reading timestamp must use UTC.", parameterName);
        }
    }
}

internal enum ReadingAttemptStatus
{
    Reading,
    Paused,
    Completed,
    Abandoned,
}
