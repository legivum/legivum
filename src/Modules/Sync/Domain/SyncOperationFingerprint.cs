using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Legivum.Modules.Sync.Domain;

/// <summary>
/// Produces the deterministic canonical fingerprint of one typed sync
/// operation request. The receipt stores only this digest, never the request
/// payload, so a retried operation can be recognized without persisting user
/// data. Segments are byte-length prefixed, so no field value can be shifted
/// into a neighbouring field.
/// </summary>
internal static class SyncOperationFingerprint
{
    private const int DigestLength = 64;

    /// <summary>
    /// PostgreSQL <c>timestamptz</c> resolution. Truncating here keeps two
    /// requests that would persist as the same instant one operation.
    /// </summary>
    private const string ObservedAtFormat = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    /// <summary>
    /// Invariant decimal form without trailing zeros, so <c>50</c> and
    /// <c>50.000</c> stay one operation exactly as reading progress treats them.
    /// </summary>
    private const string ValueFormat = "0.############################";

    private const string AbsentObservedAt = "absent";

    internal static string ForReadingProgress(
        Guid readingAttemptId,
        long expectedRevision,
        SyncReadingProgressUnit unit,
        decimal value,
        DateTimeOffset? observedAt)
    {
        var canonical = new StringBuilder();
        Append(canonical, SyncOperationKind.ReadingProgressV1.ToString());
        Append(canonical, readingAttemptId.ToString("D", CultureInfo.InvariantCulture));
        Append(canonical, expectedRevision.ToString(CultureInfo.InvariantCulture));
        Append(canonical, unit.ToString().ToLowerInvariant());
        Append(canonical, value.ToString(ValueFormat, CultureInfo.InvariantCulture));
        Append(
            canonical,
            observedAt is null
                ? AbsentObservedAt
                : observedAt.Value.ToUniversalTime()
                    .ToString(ObservedAtFormat, CultureInfo.InvariantCulture));

        return Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }

    internal static bool IsCanonical(string? candidate) =>
        candidate is { Length: DigestLength } &&
        candidate.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static void Append(StringBuilder canonical, string segment)
    {
        canonical.Append(
            Encoding.UTF8.GetByteCount(segment).ToString(CultureInfo.InvariantCulture));
        canonical.Append(':');
        canonical.Append(segment);
    }
}

internal enum SyncReadingProgressUnit
{
    Page,
    Percent,
    Location,
    Seconds,
}
