using System.Reflection;
using Legivum.Modules.Sync.Domain;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class SyncOperationReceiptTests
{
    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset CreatedAt =
        new(2026, 8, 28, 9, 15, 30, TimeSpan.Zero);

    [Fact]
    public void Applied_WithOwnerScopeAndResultingRevision_RecordsTerminalOutcome()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid operationId = Guid.CreateVersion7();

        SyncOperationReceipt receipt = SyncOperationReceipt.Applied(
            accountId,
            operationId,
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            5,
            CreatedAt);

        Assert.Equal(accountId, receipt.AccountId);
        Assert.Equal(operationId, receipt.OperationId);
        Assert.Equal(SyncOperationKind.ReadingProgressV1, receipt.Kind);
        Assert.Equal(Fingerprint, receipt.RequestFingerprint);
        Assert.Equal(SyncOperationOutcome.Applied, receipt.Outcome);
        Assert.Equal(5, receipt.ResultingRevision);
        Assert.Equal(CreatedAt, receipt.CreatedAt);
    }

    [Fact]
    public void RevisionConflict_WithoutResultingRevision_RecordsTerminalOutcome()
    {
        SyncOperationReceipt receipt = SyncOperationReceipt.RevisionConflict(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            CreatedAt);

        Assert.Equal(SyncOperationOutcome.RevisionConflict, receipt.Outcome);
        Assert.Null(receipt.ResultingRevision);
    }

    [Fact]
    public void Applied_WithUnscopedAccount_IsRejected() =>
        Assert.Throws<ArgumentException>(() => SyncOperationReceipt.Applied(
            Guid.Empty,
            Guid.CreateVersion7(),
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            5,
            CreatedAt));

    [Fact]
    public void Applied_WithNonVersion7OperationId_IsRejected() =>
        Assert.Throws<ArgumentException>(() => SyncOperationReceipt.Applied(
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            5,
            CreatedAt));

    [Fact]
    public void Applied_WithUndefinedKind_IsRejected() =>
        Assert.Throws<ArgumentException>(() => SyncOperationReceipt.Applied(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            (SyncOperationKind)97,
            Fingerprint,
            5,
            CreatedAt));

    [Theory]
    [InlineData("")]
    [InlineData("not-a-fingerprint")]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Applied_WithNonCanonicalFingerprint_IsRejected(string fingerprint) =>
        Assert.Throws<ArgumentException>(() => SyncOperationReceipt.Applied(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            SyncOperationKind.ReadingProgressV1,
            fingerprint,
            5,
            CreatedAt));

    [Fact]
    public void Applied_WithNonUtcTimestamp_IsRejected() =>
        Assert.Throws<ArgumentException>(() => SyncOperationReceipt.Applied(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            5,
            CreatedAt.ToOffset(TimeSpan.FromHours(3))));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Applied_WithoutPositiveResultingRevision_IsRejected(long resultingRevision) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SyncOperationReceipt.Applied(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            SyncOperationKind.ReadingProgressV1,
            Fingerprint,
            resultingRevision,
            CreatedAt));

    [Fact]
    public void Receipt_ExposesOnlyBoundedNonSensitiveState()
    {
        string[] properties = [.. typeof(SyncOperationReceipt)
            .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "AccountId",
                "CreatedAt",
                "Kind",
                "OperationId",
                "Outcome",
                "RequestFingerprint",
                "ResultingRevision",
            ],
            properties);
    }
}
