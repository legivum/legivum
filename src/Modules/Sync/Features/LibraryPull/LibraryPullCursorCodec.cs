using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.Sync.Features.LibraryPull;

internal enum LibraryPullCursorPhase : byte
{
    Baseline = 1,
    Changes = 2,
}

internal enum LibraryPullCursorDecodeStatus
{
    Valid,
    Invalid,
    Stale,
}

internal readonly record struct LibraryPullBaselineCursor(
    Guid AccountId,
    long AnchorVersion,
    Guid? AfterLibraryId,
    DateTimeOffset IssuedAtUtc);

internal readonly record struct LibraryPullChangesCursor(
    Guid AccountId,
    long AfterVersion,
    long TargetVersion,
    DateTimeOffset LineageStartedAtUtc);

internal readonly record struct LibraryPullCursorDecodeResult(
    LibraryPullCursorDecodeStatus Status,
    LibraryPullCursorPhase Phase,
    LibraryPullBaselineCursor? Baseline,
    LibraryPullChangesCursor? Changes)
{
    internal static LibraryPullCursorDecodeResult Invalid { get; } =
        new(LibraryPullCursorDecodeStatus.Invalid, default, null, null);

    internal static LibraryPullCursorDecodeResult Stale { get; } =
        new(LibraryPullCursorDecodeStatus.Stale, LibraryPullCursorPhase.Changes, null, null);

    internal static LibraryPullCursorDecodeResult ForBaseline(
        LibraryPullBaselineCursor cursor) =>
        new(LibraryPullCursorDecodeStatus.Valid, LibraryPullCursorPhase.Baseline, cursor, null);

    internal static LibraryPullCursorDecodeResult ForChanges(
        LibraryPullChangesCursor cursor) =>
        new(LibraryPullCursorDecodeStatus.Valid, LibraryPullCursorPhase.Changes, null, cursor);
}

/// <summary>
/// Protects the server-issued library pull cursor. The actor account is part
/// of both the Data Protection purpose chain and the authenticated payload.
/// Time is validated only after authentication, exact payload validation and
/// the embedded-account check so a foreign or forged token can never expose a
/// stale-versus-invalid validity oracle.
/// </summary>
internal sealed class LibraryPullCursorCodec(
    IDataProtectionProvider dataProtectionProvider,
    TimeProvider timeProvider)
{
    internal const byte FormatVersion = 1;
    internal const int MaximumTokenLength = 2 * 1024;
    internal const int BaselinePayloadLength = 51;
    internal const int ChangesPayloadLength = 42;
    internal const string ProtectionPurpose = "Legivum.Sync.LibraryPullCursor";
    internal const string ProtectionPurposeVersion = "v1";
    internal static readonly TimeSpan BaselineLifetime = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan ChangeLineageLifetime = TimeSpan.FromDays(30);

    private const int AccountOffset = 2;
    private const int BaselineAnchorOffset = 18;
    private const int BaselineAfterPresentOffset = 26;
    private const int BaselineAfterLibraryOffset = 27;
    private const int BaselineIssuedAtOffset = 43;
    private const int ChangesAfterOffset = 18;
    private const int ChangesTargetOffset = 26;
    private const int ChangesLineageOffset = 34;

    private readonly IDataProtectionProvider _dataProtectionProvider =
        dataProtectionProvider ?? throw new ArgumentNullException(nameof(dataProtectionProvider));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    internal string EncodeBaseline(LibraryPullBaselineCursor cursor)
    {
        ValidateBaselineForEncoding(cursor);
        byte[] payload = new byte[BaselinePayloadLength];
        payload[0] = FormatVersion;
        payload[1] = (byte)LibraryPullCursorPhase.Baseline;
        WriteGuid(cursor.AccountId, payload.AsSpan(AccountOffset, 16));
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(BaselineAnchorOffset, sizeof(long)),
            cursor.AnchorVersion);
        payload[BaselineAfterPresentOffset] = cursor.AfterLibraryId.HasValue ? (byte)1 : (byte)0;
        if (cursor.AfterLibraryId is Guid afterLibraryId)
        {
            WriteGuid(afterLibraryId, payload.AsSpan(BaselineAfterLibraryOffset, 16));
        }
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(BaselineIssuedAtOffset, sizeof(long)),
            cursor.IssuedAtUtc.UtcTicks);
        return Protect(cursor.AccountId, payload);
    }

    internal string EncodeChanges(LibraryPullChangesCursor cursor)
    {
        ValidateChangesForEncoding(cursor);
        byte[] payload = new byte[ChangesPayloadLength];
        payload[0] = FormatVersion;
        payload[1] = (byte)LibraryPullCursorPhase.Changes;
        WriteGuid(cursor.AccountId, payload.AsSpan(AccountOffset, 16));
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(ChangesAfterOffset, sizeof(long)),
            cursor.AfterVersion);
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(ChangesTargetOffset, sizeof(long)),
            cursor.TargetVersion);
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(ChangesLineageOffset, sizeof(long)),
            cursor.LineageStartedAtUtc.UtcTicks);
        return Protect(cursor.AccountId, payload);
    }

    internal LibraryPullCursorDecodeResult Decode(
        Guid actorAccountId,
        string? token)
    {
        if (actorAccountId == Guid.Empty || !TryDecodeTransport(token, out byte[] protectedPayload))
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }

        byte[]? payload = null;
        try
        {
            payload = CreateProtector(actorAccountId).Unprotect(protectedPayload);
            if (payload.Length < 2 || payload[0] != FormatVersion)
            {
                return LibraryPullCursorDecodeResult.Invalid;
            }

            LibraryPullCursorPhase phase = (LibraryPullCursorPhase)payload[1];
            if ((phase is LibraryPullCursorPhase.Baseline &&
                 payload.Length != BaselinePayloadLength) ||
                (phase is LibraryPullCursorPhase.Changes &&
                 payload.Length != ChangesPayloadLength) ||
                phase is not (LibraryPullCursorPhase.Baseline or LibraryPullCursorPhase.Changes))
            {
                return LibraryPullCursorDecodeResult.Invalid;
            }

            Guid embeddedAccountId = ReadGuid(payload.AsSpan(AccountOffset, 16));
            if (embeddedAccountId == Guid.Empty || embeddedAccountId != actorAccountId)
            {
                return LibraryPullCursorDecodeResult.Invalid;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (now.Offset != TimeSpan.Zero)
            {
                throw new InvalidOperationException("The cursor clock must return UTC.");
            }

            return phase is LibraryPullCursorPhase.Baseline
                ? DecodeBaseline(payload, embeddedAccountId, now)
                : DecodeChanges(payload, embeddedAccountId, now);
        }
        catch (CryptographicException)
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }
        catch (FormatException)
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }
        catch (ArgumentOutOfRangeException)
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedPayload);
            if (payload is not null)
            {
                CryptographicOperations.ZeroMemory(payload);
            }
        }
    }

    private static LibraryPullCursorDecodeResult DecodeBaseline(
        ReadOnlySpan<byte> payload,
        Guid accountId,
        DateTimeOffset now)
    {
        long anchorVersion = BinaryPrimitives.ReadInt64BigEndian(
            payload.Slice(BaselineAnchorOffset, sizeof(long)));
        byte afterPresent = payload[BaselineAfterPresentOffset];
        Guid afterLibraryId = ReadGuid(payload.Slice(BaselineAfterLibraryOffset, 16));
        long issuedAtTicks = BinaryPrimitives.ReadInt64BigEndian(
            payload.Slice(BaselineIssuedAtOffset, sizeof(long)));
        if (anchorVersion < 0 ||
            afterPresent > 1 ||
            (afterPresent == 0 && afterLibraryId != Guid.Empty) ||
            (afterPresent == 1 && afterLibraryId == Guid.Empty))
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }

        var issuedAt = new DateTimeOffset(issuedAtTicks, TimeSpan.Zero);
        if (!IsWithinLifetime(issuedAt, now, BaselineLifetime))
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }

        return LibraryPullCursorDecodeResult.ForBaseline(
            new LibraryPullBaselineCursor(
                accountId,
                anchorVersion,
                afterPresent == 1 ? afterLibraryId : null,
                issuedAt));
    }

    private static LibraryPullCursorDecodeResult DecodeChanges(
        ReadOnlySpan<byte> payload,
        Guid accountId,
        DateTimeOffset now)
    {
        long afterVersion = BinaryPrimitives.ReadInt64BigEndian(
            payload.Slice(ChangesAfterOffset, sizeof(long)));
        long targetVersion = BinaryPrimitives.ReadInt64BigEndian(
            payload.Slice(ChangesTargetOffset, sizeof(long)));
        long lineageTicks = BinaryPrimitives.ReadInt64BigEndian(
            payload.Slice(ChangesLineageOffset, sizeof(long)));
        if (afterVersion < 0 || targetVersion < afterVersion)
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }

        var lineageStartedAt = new DateTimeOffset(lineageTicks, TimeSpan.Zero);
        if (lineageStartedAt > now)
        {
            return LibraryPullCursorDecodeResult.Invalid;
        }
        if (now.UtcTicks - lineageStartedAt.UtcTicks >= ChangeLineageLifetime.Ticks)
        {
            return LibraryPullCursorDecodeResult.Stale;
        }

        return LibraryPullCursorDecodeResult.ForChanges(
            new LibraryPullChangesCursor(
                accountId,
                afterVersion,
                targetVersion,
                lineageStartedAt));
    }

    private string Protect(Guid accountId, byte[] payload)
    {
        try
        {
            byte[] protectedPayload = CreateProtector(accountId).Protect(payload);
            try
            {
                string token = WebEncoders.Base64UrlEncode(protectedPayload);
                if (token.Length > MaximumTokenLength)
                {
                    throw new InvalidOperationException("The protected cursor exceeds its transport bound.");
                }
                return token;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(protectedPayload);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private IDataProtector CreateProtector(Guid accountId) =>
        _dataProtectionProvider.CreateProtector(
            ProtectionPurpose,
            ProtectionPurposeVersion,
            accountId.ToString("N"));

    private static bool TryDecodeTransport(
        string? token,
        out byte[] protectedPayload)
    {
        protectedPayload = [];
        if (string.IsNullOrEmpty(token) || token.Length > MaximumTokenLength)
        {
            return false;
        }
        foreach (char character in token)
        {
            if (!IsBase64UrlCharacter(character))
            {
                return false;
            }
        }

        try
        {
            protectedPayload = WebEncoders.Base64UrlDecode(token);
            bool canonical = protectedPayload.Length > 0 &&
                string.Equals(
                    WebEncoders.Base64UrlEncode(protectedPayload),
                    token,
                    StringComparison.Ordinal);
            if (!canonical)
            {
                CryptographicOperations.ZeroMemory(protectedPayload);
                protectedPayload = [];
            }
            return canonical;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsWithinLifetime(
        DateTimeOffset issuedAt,
        DateTimeOffset now,
        TimeSpan lifetime) =>
        issuedAt <= now && now.UtcTicks - issuedAt.UtcTicks < lifetime.Ticks;

    private static bool IsBase64UrlCharacter(char character) =>
        character is >= 'A' and <= 'Z' or
            >= 'a' and <= 'z' or
            >= '0' and <= '9' or '-' or '_';

    private static Guid ReadGuid(ReadOnlySpan<byte> source) =>
        new(source, bigEndian: true);

    private static void WriteGuid(Guid value, Span<byte> destination) =>
        value.TryWriteBytes(destination, bigEndian: true, out _);

    private static void ValidateBaselineForEncoding(LibraryPullBaselineCursor cursor)
    {
        if (cursor.AccountId == Guid.Empty || cursor.AfterLibraryId == Guid.Empty)
        {
            throw new ArgumentException("The baseline cursor identity is invalid.", nameof(cursor));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(cursor.AnchorVersion);
        EnsureUtc(cursor.IssuedAtUtc, nameof(cursor));
    }

    private static void ValidateChangesForEncoding(LibraryPullChangesCursor cursor)
    {
        if (cursor.AccountId == Guid.Empty ||
            cursor.AfterVersion < 0 ||
            cursor.TargetVersion < cursor.AfterVersion)
        {
            throw new ArgumentException("The changes cursor position is invalid.", nameof(cursor));
        }
        EnsureUtc(cursor.LineageStartedAtUtc, nameof(cursor));
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The cursor timestamp must use UTC.", parameterName);
        }
    }
}
