using Legivum.Modules.Reading.Domain;
using Xunit;

namespace Legivum.Reading.UnitTests;

public sealed class ReadingTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidPersonalTarget_CreatesReadingRoot()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid workId = Guid.CreateVersion7();

        ReadingRecord reading = ReadingRecord.Create(accountId, workId, "The Republic", Now);

        Assert.NotEqual(Guid.Empty, reading.Id);
        Assert.Equal(accountId, reading.AccountId);
        Assert.Equal(workId, reading.WorkId);
        Assert.Equal("The Republic", reading.TitleSnapshot);
        Assert.Empty(reading.Attempts);
    }

    [Fact]
    public void StartAttempt_WhenAnotherAttemptIsOpen_RejectsDuplicateOpenAttempt()
    {
        ReadingRecord reading = CreateReading();
        reading.StartAttempt(null, null, new DateOnly(2026, 8, 1), Now);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            reading.StartAttempt(null, null, null, Now.AddMinutes(1)));

        Assert.Equal("The reading already has an open attempt.", error.Message);
    }

    [Fact]
    public void StartAttempt_AfterCompletion_PreservesOldAttemptAndCreatesReread()
    {
        ReadingRecord reading = CreateReading();
        ReadingAttempt first = reading.StartAttempt(null, null, null, Now);
        first.ChangeStatus(
            ReadingAttemptStatus.Completed,
            new DateOnly(2026, 8, 17),
            Now.AddMinutes(1));

        ReadingAttempt second = reading.StartAttempt(
            Guid.CreateVersion7(),
            null,
            new DateOnly(2026, 8, 17),
            Now.AddMinutes(2));

        Assert.Equal(2, reading.Attempts.Count);
        Assert.Equal(ReadingAttemptStatus.Completed, first.Status);
        Assert.Equal(ReadingAttemptStatus.Reading, second.Status);
    }

    [Theory]
    [InlineData((int)ReadingProgressUnit.Page, 42)]
    [InlineData((int)ReadingProgressUnit.Percent, 37.5)]
    [InlineData((int)ReadingProgressUnit.Location, 812)]
    [InlineData((int)ReadingProgressUnit.Seconds, 3600)]
    public void AppendProgress_WithSupportedUnit_PreservesHistoryAndLatest(
        int unitValue,
        double value)
    {
        var unit = (ReadingProgressUnit)unitValue;
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);

        ProgressObservation first = attempt.AppendProgress(
            unit,
            (decimal)value,
            Now.AddMinutes(1),
            Now.AddMinutes(2));
        ProgressObservation second = attempt.AppendProgress(
            unit,
            (decimal)value + 1,
            Now.AddMinutes(3),
            Now.AddMinutes(4));

        Assert.Equal(2, attempt.Progress.Count);
        Assert.Equal(1, first.Ordinal);
        Assert.Equal(2, second.Ordinal);
        Assert.Equal(2, attempt.ProgressSequence);
        Assert.Same(second, attempt.LatestProgress);
        Assert.Equal(3, attempt.Revision);
    }

    [Fact]
    public void AppendProgress_AfterCompletion_RemainsAllowed()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(1));

        ProgressObservation observation = attempt.AppendProgress(
            ReadingProgressUnit.Percent,
            100m,
            Now,
            Now.AddMinutes(2));

        Assert.Equal(100m, observation.Value);
    }

    [Theory]
    [InlineData((int)ReadingProgressUnit.Page, -1)]
    [InlineData((int)ReadingProgressUnit.Page, 1.5)]
    [InlineData((int)ReadingProgressUnit.Percent, 100.001)]
    [InlineData((int)ReadingProgressUnit.Location, 1.1)]
    [InlineData((int)ReadingProgressUnit.Seconds, 100000001)]
    public void AppendProgress_WithInvalidValue_RejectsObservation(
        int unitValue,
        double value)
    {
        var unit = (ReadingProgressUnit)unitValue;
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);

        Assert.Throws<ArgumentOutOfRangeException>(() => attempt.AppendProgress(
            unit,
            (decimal)value,
            Now,
            Now.AddMinutes(1)));
    }

    [Fact]
    public void ChangeStatus_FromTerminalState_RejectsMutation()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Abandoned, null, Now.AddMinutes(1));

        Assert.Throws<InvalidOperationException>(() => attempt.ChangeStatus(
            ReadingAttemptStatus.Reading,
            null,
            Now.AddMinutes(2)));
    }

    [Fact]
    public void Reopen_TerminalAttempt_ReturnsItPausedWithoutLosingProgress()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.AppendProgress(ReadingProgressUnit.Page, 42, Now, Now.AddMinutes(1));
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(2));

        attempt.Reopen(Now.AddMinutes(3));

        Assert.Equal(ReadingAttemptStatus.Paused, attempt.Status);
        Assert.Null(attempt.FinishedOn);
        Assert.Single(attempt.Progress);
        Assert.Equal(4, attempt.Revision);
    }

    [Fact]
    public void CorrectHistory_ChangesTerminalOutcomeAndDates()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(1));

        attempt.CorrectHistory(
            ReadingAttemptStatus.Abandoned,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 16),
            Now.AddMinutes(2));

        Assert.Equal(ReadingAttemptStatus.Abandoned, attempt.Status);
        Assert.Equal(new DateOnly(2026, 8, 1), attempt.StartedOn);
        Assert.Equal(new DateOnly(2026, 8, 16), attempt.FinishedOn);
    }

    [Fact]
    public void CorrectHistory_WithUnchangedValues_AdvancesRevisionForReplaySafety()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(1));
        long revision = attempt.Revision;

        attempt.CorrectHistory(
            ReadingAttemptStatus.Completed,
            null,
            new DateOnly(2026, 8, 17),
            Now.AddMinutes(2));

        Assert.Equal(revision + 1, attempt.Revision);
        Assert.Equal(Now.AddMinutes(2), attempt.UpdatedAt);
    }

    [Fact]
    public void TrashAndRestore_PreserveAttemptAndProgress()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.AppendProgress(ReadingProgressUnit.Percent, 100, Now, Now.AddMinutes(1));
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(2));

        attempt.MoveToTrash(Now.AddMinutes(3));
        Assert.True(attempt.IsTrashed);
        Assert.Throws<InvalidOperationException>(() => attempt.AppendProgress(
            ReadingProgressUnit.Page,
            1,
            Now,
            Now.AddMinutes(4)));

        attempt.Restore(Now.AddMinutes(5));

        Assert.False(attempt.IsTrashed);
        Assert.Single(attempt.Progress);
        Assert.Equal(5, attempt.Revision);
    }

    [Fact]
    public void Reopen_TrashedAttempt_IsRejected()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(1));
        attempt.MoveToTrash(Now.AddMinutes(2));

        Assert.Throws<InvalidOperationException>(() => attempt.Reopen(Now.AddMinutes(3)));
    }

    [Fact]
    public void Session_StartAndStop_PreservesClockContextAndPlainTextNote()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid readingId = Guid.CreateVersion7();
        ReadingSession session = ReadingSession.Start(
            accountId,
            readingId,
            Now,
            "Europe/Istanbul",
            180,
            "  First chapter  ");

        session.Stop(Now.AddMinutes(42), "Last paragraph\r\nNeeds review");

        Assert.Equal(accountId, session.AccountId);
        Assert.Equal(readingId, session.ReadingId);
        Assert.Equal("Europe/Istanbul", session.TimeZoneId);
        Assert.Equal(180, session.UtcOffsetMinutes);
        Assert.Equal(Now.AddMinutes(42), session.EndedAt);
        Assert.Equal("Last paragraph\nNeeds review", session.Note);
        Assert.Equal(2, session.Revision);
    }

    [Fact]
    public void Session_StopTwice_RejectsSecondStop()
    {
        ReadingSession session = ReadingSession.Start(
            Guid.CreateVersion7(),
            null,
            Now,
            "UTC",
            0,
            null);
        session.Stop(Now.AddMinutes(1), null);

        Assert.Throws<InvalidOperationException>(() =>
            session.Stop(Now.AddMinutes(2), null));
    }

    [Fact]
    public void Session_WithInvalidTimeZoneOffset_RejectsStart()
    {
        Assert.Throws<ArgumentException>(() => ReadingSession.Start(
            Guid.CreateVersion7(),
            null,
            Now,
            "Europe/Istanbul",
            0,
            null));
    }

    private static ReadingRecord CreateReading() =>
        ReadingRecord.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "The Republic",
            Now);
}
