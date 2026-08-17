namespace Legivum.Modules.Reading.Domain;

internal sealed class ReadingAttempt
{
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
    internal DateOnly? FinishedOn { get; private set; }
    internal long Revision { get; private set; }
    internal long ProgressSequence { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }
    internal IReadOnlyCollection<ProgressObservation> Progress => progress;
    internal ProgressObservation? LatestProgress => progress.Count == 0 ? null : progress[^1];
    internal bool IsOpen => Status is ReadingAttemptStatus.Reading or ReadingAttemptStatus.Paused;

    internal static ReadingAttempt Start(
        Guid readingId,
        Guid? editionId,
        Guid? copyId,
        DateOnly? startedOn,
        DateTimeOffset now)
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
            Id = Guid.CreateVersion7(),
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
        AdvanceRevision(now);
    }

    internal ProgressObservation AppendProgress(
        ReadingProgressUnit unit,
        decimal value,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt)
    {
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
