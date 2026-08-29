using Legivum.Modules.Sync.Domain;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class SyncOperationFingerprintTests
{
    private static readonly Guid AttemptId =
        Guid.Parse("0198f3c2-1c40-7b7a-9a1e-3f5c7d2b4e60");
    private static readonly DateTimeOffset ObservedAt =
        new(2026, 8, 28, 9, 15, 30, 250, TimeSpan.Zero);

    [Fact]
    public void ForReadingProgress_WithIdenticalRequest_ReturnsStableLowercaseHexDigest()
    {
        string first = Fingerprint();
        string second = Fingerprint();

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.All(first, character =>
            Assert.True("0123456789abcdef".Contains(character, StringComparison.Ordinal)));
        Assert.True(SyncOperationFingerprint.IsCanonical(first));
    }

    [Fact]
    public void ForReadingProgress_WithEquivalentDecimalScale_ReturnsSameFingerprint() =>
        Assert.Equal(
            Fingerprint(value: 50m),
            Fingerprint(value: 50.000m));

    [Fact]
    public void ForReadingProgress_WithSameInstantInAnotherOffset_ReturnsSameFingerprint() =>
        Assert.Equal(
            Fingerprint(observedAt: ObservedAt),
            Fingerprint(observedAt: ObservedAt.ToOffset(TimeSpan.FromHours(3))));

    [Fact]
    public void ForReadingProgress_WithSubMicrosecondObservedAtDifference_ReturnsSameFingerprint() =>
        Assert.Equal(
            Fingerprint(observedAt: ObservedAt),
            Fingerprint(observedAt: ObservedAt.AddTicks(3)));

    [Fact]
    public void ForReadingProgress_WithUnitCaseVariant_ReturnsSameFingerprint() =>
        Assert.Equal(
            Fingerprint(unit: "Percent"),
            Fingerprint(unit: "pErCeNt"));

    [Fact]
    public void ForReadingProgress_WithSurroundingUnitWhitespace_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(unit: "Percent"),
            Fingerprint(unit: " Percent "));

    [Fact]
    public void ForReadingProgress_WithDifferentReadingAttempt_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(),
            Fingerprint(readingAttemptId: Guid.Parse("0198f3c2-1c40-7b7a-9a1e-3f5c7d2b4e61")));

    [Fact]
    public void ForReadingProgress_WithDifferentExpectedRevision_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(expectedRevision: 4),
            Fingerprint(expectedRevision: 5));

    [Fact]
    public void ForReadingProgress_WithDifferentUnit_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(unit: "Percent"),
            Fingerprint(unit: "Page"));

    [Fact]
    public void ForReadingProgress_WithDifferentValue_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(value: 50m),
            Fingerprint(value: 50.5m));

    [Fact]
    public void ForReadingProgress_WithDifferentObservedAt_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(observedAt: ObservedAt),
            Fingerprint(observedAt: ObservedAt.AddSeconds(1)));

    [Fact]
    public void ForReadingProgress_WithoutObservedAt_ReturnsDifferentFingerprint() =>
        Assert.NotEqual(
            Fingerprint(observedAt: ObservedAt),
            SyncOperationFingerprint.ForReadingProgress(AttemptId, 4, "Percent", 50m, null));

    [Fact]
    public void ForReadingProgress_WithMissingUnit_IsRejected() =>
        Assert.Throws<ArgumentNullException>(() => Fingerprint(unit: null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public void IsCanonical_WithUnboundedOrNonHexValue_ReturnsFalse(string? candidate) =>
        Assert.False(SyncOperationFingerprint.IsCanonical(candidate));

    private static string Fingerprint(
        Guid? readingAttemptId = null,
        long expectedRevision = 4,
        string unit = "Percent",
        decimal value = 50m,
        DateTimeOffset? observedAt = null) =>
        SyncOperationFingerprint.ForReadingProgress(
            readingAttemptId ?? AttemptId,
            expectedRevision,
            unit,
            value,
            observedAt ?? ObservedAt);
}
