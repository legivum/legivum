namespace Legivum.Modules.Reading.Domain;

internal sealed class ProgressObservation
{
    private const decimal MaximumIntegralValue = 100_000_000m;

    private ProgressObservation()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AttemptId { get; private set; }
    internal long Ordinal { get; private set; }
    internal ReadingProgressUnit Unit { get; private set; }
    internal decimal Value { get; private set; }
    internal DateTimeOffset OccurredAt { get; private set; }
    internal DateTimeOffset RecordedAt { get; private set; }

    internal static ProgressObservation Create(
        Guid attemptId,
        long ordinal,
        ReadingProgressUnit unit,
        decimal value,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt)
    {
        if (attemptId == Guid.Empty || ordinal <= 0 || !Enum.IsDefined(unit))
        {
            throw new ArgumentException("Progress observation identity is invalid.");
        }
        if (!IsValidValue(unit, value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        if (occurredAt.Offset != TimeSpan.Zero ||
            recordedAt.Offset != TimeSpan.Zero ||
            occurredAt > recordedAt)
        {
            throw new ArgumentException("Progress observation timestamp is invalid.");
        }

        return new ProgressObservation
        {
            Id = Guid.CreateVersion7(),
            AttemptId = attemptId,
            Ordinal = ordinal,
            Unit = unit,
            Value = value,
            OccurredAt = occurredAt,
            RecordedAt = recordedAt,
        };
    }

    private static bool IsValidValue(ReadingProgressUnit unit, decimal value) =>
        unit switch
        {
            ReadingProgressUnit.Percent => value is >= 0m and <= 100m &&
                decimal.Round(value, 3) == value,
            ReadingProgressUnit.Page or
            ReadingProgressUnit.Location or
            ReadingProgressUnit.Seconds => value is >= 0m and <= MaximumIntegralValue &&
                decimal.Truncate(value) == value,
            _ => false,
        };
}

internal enum ReadingProgressUnit
{
    Page,
    Percent,
    Location,
    Seconds,
}
