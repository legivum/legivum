using System.Globalization;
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
            finishedYear: null,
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
            finishedYear: null,
            Now.AddMinutes(2));

        Assert.Equal(revision + 1, attempt.Revision);
        Assert.Equal(Now.AddMinutes(2), attempt.UpdatedAt);
    }

    [Fact]
    public void RecordFinished_WithoutDates_InventsNone()
    {
        ReadingAttempt attempt = CreateReading().RecordEnded(
            ReadingAttemptStatus.Completed, null, null, null, null, null, Now);

        Assert.Equal(ReadingAttemptStatus.Completed, attempt.Status);
        Assert.Null(attempt.StartedOn);
        Assert.Null(attempt.FinishedOn);
        Assert.Null(attempt.FinishedYear);
    }

    [Fact]
    public void FinishedYear_ReplacesTheDate_AndLeavesWithReopening()
    {
        ReadingAttempt attempt = CreateReading().StartAttempt(null, null, null, Now);
        attempt.ChangeStatus(ReadingAttemptStatus.Completed, null, Now.AddMinutes(1));

        attempt.CorrectHistory(ReadingAttemptStatus.Completed, null, null, 2023, Now.AddMinutes(2));
        Assert.Null(attempt.FinishedOn);
        Assert.Equal(2023, attempt.FinishedYear);

        attempt.Reopen(Now.AddMinutes(3));
        Assert.Null(attempt.FinishedYear);
    }

    [Theory]
    [InlineData(null, "2026-08-01", 2026)]
    [InlineData(null, null, 1899)]
    [InlineData(null, null, 2027)]
    [InlineData("2026-01-01", null, 2025)]
    public void RecordFinished_WithImpossibleYear_IsRejected(string? startedOn, string? finishedOn, int year)
    {
        ReadingRecord reading = CreateReading();

        Assert.Throws<ArgumentOutOfRangeException>(() => reading.RecordEnded(
            ReadingAttemptStatus.Completed,
            null,
            null,
            startedOn is null ? null : DateOnly.Parse(startedOn, CultureInfo.InvariantCulture),
            finishedOn is null ? null : DateOnly.Parse(finishedOn, CultureInfo.InvariantCulture),
            year,
            Now));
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
            "  First chapter  ",
            Now);

        session.Stop(
            Now.AddMinutes(42),
            "Last paragraph\r\nNeeds review",
            Now.AddMinutes(50));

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
            null,
            Now);
        session.Stop(Now.AddMinutes(1), null, Now.AddMinutes(1));

        Assert.Throws<InvalidOperationException>(() =>
            session.Stop(Now.AddMinutes(2), null, Now.AddMinutes(2)));
    }

    [Fact]
    public void Session_HeardOfLater_KeepsItsOwnTimesButNoneOfTheFuture()
    {
        Guid id = Guid.CreateVersion7();
        ReadingSession session = ReadingSession.Start(
            Guid.CreateVersion7(), null, Now.AddHours(-3), "UTC", 0, null, Now, id);

        Assert.Equal(id, session.Id);
        Assert.Equal(Now.AddHours(-3), session.StartedAt);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            session.Stop(Now.AddMinutes(1), null, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            session.Stop(Now.AddHours(-4), null, Now));
        session.Stop(Now.AddHours(-2), null, Now);
        Assert.Equal(Now.AddHours(-2), session.EndedAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => ReadingSession.Start(
            Guid.CreateVersion7(), null, Now.AddMinutes(1), "UTC", 0, null, Now));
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
            null,
            Now));
    }

    [Fact]
    public void Session_RecordedAfterwards_KeepsItsPastTimesAndSource()
    {
        Guid id = Guid.CreateVersion7();
        ReadingSession session = RecordPastSession(id, Now.AddHours(-3), Now.AddHours(-2));

        Assert.Equal(id, session.Id);
        Assert.False(session.IsActive);
        Assert.Equal(Now.AddHours(-3), session.StartedAt);
        Assert.Equal(Now.AddHours(-2), session.EndedAt);
        Assert.Equal(ReadingSessionSource.Manual, session.Source);
        Assert.Equal(Now, session.CreatedAt);
    }

    [Theory]
    [InlineData(-60, 1)]
    [InlineData(5, 10)]
    [InlineData(-60, -90)]
    public void Session_RecordedWithAFutureOrReversedInterval_IsRejected(
        int startMinutes,
        int endMinutes)
    {
        Assert.ThrowsAny<ArgumentException>(() => RecordPastSession(
            Guid.CreateVersion7(),
            Now.AddMinutes(startMinutes),
            Now.AddMinutes(endMinutes)));
    }

    [Fact]
    public void Session_Correct_ReplacesTimesReadingAndNoteButNotTheSource()
    {
        ReadingSession session = ReadingSession.Start(
            Guid.CreateVersion7(), null, Now.AddHours(-2), "UTC", 0, "typo", Now.AddHours(-2));
        session.Stop(Now.AddHours(-1), "typo", Now.AddHours(-1));
        Guid readingId = Guid.CreateVersion7();

        session.Correct(
            readingId, Now.AddHours(-5), Now.AddHours(-4), "Europe/Istanbul", 180, " fixed ", false, Now);

        Assert.Equal(readingId, session.ReadingId);
        Assert.Equal(Now.AddHours(-5), session.StartedAt);
        Assert.Equal(Now.AddHours(-4), session.EndedAt);
        Assert.Equal("Europe/Istanbul", session.TimeZoneId);
        Assert.Equal("fixed", session.Note);
        Assert.Equal(ReadingSessionSource.Web, session.Source);
        Assert.False(session.TimesKnown);
        Assert.Equal(3, session.Revision);
    }

    [Fact]
    public void Session_RejectedCorrection_ChangesNothing()
    {
        ReadingSession session = RecordPastSession(
            Guid.CreateVersion7(), Now.AddHours(-3), Now.AddHours(-2));

        Assert.ThrowsAny<ArgumentException>(() => session.Correct(
            null, Now.AddHours(-1), Now, "UTC", 0, new string('x', 2_001), true, Now));

        Assert.Equal(Now.AddHours(-3), session.StartedAt);
        Assert.Equal(1, session.Revision);
    }

    [Fact]
    public void Session_Trash_IsReversibleAndBlocksCorrections()
    {
        ReadingSession session = RecordPastSession(
            Guid.CreateVersion7(), Now.AddHours(-3), Now.AddHours(-2));

        session.MoveToTrash(Now.AddMinutes(1));
        Assert.True(session.IsTrashed);
        Assert.Throws<InvalidOperationException>(() => session.Correct(
            null, Now.AddHours(-3), Now.AddHours(-2), "UTC", 0, null, true, Now.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(() => session.MoveToTrash(Now.AddMinutes(2)));

        session.Restore(Now.AddMinutes(3));
        Assert.False(session.IsTrashed);
        Assert.Throws<InvalidOperationException>(() => session.Restore(Now.AddMinutes(4)));
    }

    [Fact]
    public void Session_StillRunning_CannotBeCorrectedOrTrashed()
    {
        ReadingSession session = ReadingSession.Start(
            Guid.CreateVersion7(), null, Now, "UTC", 0, null, Now);

        Assert.Throws<InvalidOperationException>(() => session.MoveToTrash(Now));
        Assert.Throws<InvalidOperationException>(() => session.Correct(
            null, Now, Now, "UTC", 0, null, true, Now));
    }

    [Fact]
    public void Reading_CopiedFromElsewhere_GetsItsOwnTimesAndCanGoOn()
    {
        ReadingRecord reading = CreateReading();

        reading.RestoreTimes(Now.AddDays(-9), Now.AddDays(-3));
        Assert.Equal(Now.AddDays(-9), reading.CreatedAt);
        Assert.Equal(Now.AddDays(-3), reading.UpdatedAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => reading.RestoreTimes(Now, Now.AddDays(-1)));
        Assert.Throws<ArgumentException>(() => reading.RestoreTimes(
            Now.ToOffset(TimeSpan.FromHours(3)), Now.AddDays(1)));

        reading.StartAttempt(null, null, null, Now);
        Assert.Equal(Now, reading.UpdatedAt);
    }

    private static ReadingSession RecordPastSession(
        Guid id,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt) =>
        ReadingSession.Record(
            id, Guid.CreateVersion7(), null, startedAt, endedAt, "UTC", 0, null, true, Now);

    private static ReadingRecord CreateReading() =>
        ReadingRecord.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "The Republic",
            Now);
}
