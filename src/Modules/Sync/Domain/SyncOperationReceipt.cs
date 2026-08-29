namespace Legivum.Modules.Sync.Domain;

/// <summary>
/// The account-scoped terminal result of one typed sync operation. The receipt
/// carries only bounded identifiers and outcome metadata: no request payload,
/// no result document, no credential and no user-authored text.
/// </summary>
internal sealed class SyncOperationReceipt
{
    private SyncOperationReceipt()
    {
    }

    internal Guid AccountId { get; private set; }
    internal Guid OperationId { get; private set; }
    internal SyncOperationKind Kind { get; private set; }
    internal string RequestFingerprint { get; private set; } = string.Empty;
    internal SyncOperationOutcome Outcome { get; private set; }
    internal long? ResultingRevision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static SyncOperationReceipt Applied(
        Guid accountId,
        Guid operationId,
        SyncOperationKind kind,
        string requestFingerprint,
        long resultingRevision,
        DateTimeOffset createdAt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(resultingRevision, 1);
        return Create(
            accountId,
            operationId,
            kind,
            requestFingerprint,
            SyncOperationOutcome.Applied,
            resultingRevision,
            createdAt);
    }

    internal static SyncOperationReceipt RevisionConflict(
        Guid accountId,
        Guid operationId,
        SyncOperationKind kind,
        string requestFingerprint,
        DateTimeOffset createdAt) =>
        Create(
            accountId,
            operationId,
            kind,
            requestFingerprint,
            SyncOperationOutcome.RevisionConflict,
            null,
            createdAt);

    private static SyncOperationReceipt Create(
        Guid accountId,
        Guid operationId,
        SyncOperationKind kind,
        string requestFingerprint,
        SyncOperationOutcome outcome,
        long? resultingRevision,
        DateTimeOffset createdAt)
    {
        if (accountId == Guid.Empty ||
            !SyncOperationId.IsVersion7(operationId) ||
            !Enum.IsDefined(kind) ||
            !Enum.IsDefined(outcome))
        {
            throw new ArgumentException("Sync operation receipt identity is invalid.");
        }
        if (!SyncOperationFingerprint.IsCanonical(requestFingerprint))
        {
            throw new ArgumentException(
                "Sync operation request fingerprint is invalid.",
                nameof(requestFingerprint));
        }
        if (createdAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException(
                "Sync operation receipt timestamp must use UTC.",
                nameof(createdAt));
        }

        return new SyncOperationReceipt
        {
            AccountId = accountId,
            OperationId = operationId,
            Kind = kind,
            RequestFingerprint = requestFingerprint,
            Outcome = outcome,
            ResultingRevision = resultingRevision,
            CreatedAt = createdAt,
        };
    }
}

internal enum SyncOperationKind
{
    ReadingProgressV1,
}

internal enum SyncOperationOutcome
{
    Applied,
    RevisionConflict,
}
