namespace Legivum.Modules.Media.Domain;

internal sealed class CoverOperation
{
    private CoverOperation() { }

    internal Guid AccountId { get; private set; }
    internal Guid OperationId { get; private set; }
    internal string Fingerprint { get; private set; } = string.Empty;
    internal Guid LibraryId { get; private set; }
    internal Guid CatalogEntryId { get; private set; }
    internal long ResultRevision { get; private set; }
    internal bool ResultPresent { get; private set; }
    internal bool ResultSpinePresent { get; private set; }
    // The design after the operation, so a replay answers exactly as the
    // original request did (rows written before designs existed hold null).
    internal string? ResultDesign { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static CoverOperation Create(Guid accountId, Guid operationId, string fingerprint,
        BookCover cover, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(cover);
        if (accountId == Guid.Empty || operationId == Guid.Empty || fingerprint.Length != 64 ||
            fingerprint.Any(character => !char.IsAsciiHexDigitLower(character)) ||
            cover.Revision <= 0 || createdAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The cover operation is invalid.");
        }
        return new CoverOperation
        {
            AccountId = accountId,
            OperationId = operationId,
            Fingerprint = fingerprint,
            LibraryId = cover.LibraryId,
            CatalogEntryId = cover.CatalogEntryId,
            ResultRevision = cover.Revision,
            ResultPresent = cover.ObjectId is not null,
            ResultSpinePresent = cover.SpineObjectId is not null,
            ResultDesign = cover.Design,
            CreatedAt = createdAt,
        };
    }
}
