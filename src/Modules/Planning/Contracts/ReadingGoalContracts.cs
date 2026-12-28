namespace Legivum.Modules.Planning.Contracts;

// Without an expected revision the reader saw no goal for that year yet.
public sealed record SetYearlyGoalRequest(
    int TargetBooks,
    long? ExpectedRevision = null);

public sealed record YearlyGoalResponse(
    int Year,
    // Null when the reader set no goal for this year.
    int? TargetBooks,
    // Readings finished in that year. A book read twice counts twice; a reading
    // whose finish date is unknown belongs to no year.
    int FinishedBooks,
    long? Revision);

// Reads one account's yearly goal for another module.
public interface IAccountGoalReader
{
    // This year when none is given. Null when the year is out of range.
    Task<YearlyGoalResponse?> ReadAsync(
        Guid accountId,
        int? year,
        CancellationToken cancellationToken);
}
