using System.Buffers.Binary;
using System.Security.Cryptography;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.Sync.Features;

internal sealed record LibraryPullToken(Guid AccountId, LibraryPullPosition Position, DateTimeOffset StartedAt);
internal enum LibraryPullCursorStatus { Valid, Invalid, Stale }

internal sealed class LibraryPullCursorCodec(
    IDataProtectionProvider protection, LibrarySyncPolicy policy, TimeProvider clock)
{
    internal const string Purpose = "Legivum.Sync.LibraryPull.v1";
    internal const int MaximumEncodedLength = 2048;
    // Fixed binary schema: version, phase, account, stream, after, target, library, UTC ticks.
    internal const int PayloadLength = 74;

    internal string Encode(LibraryPullToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        byte[] payload = new byte[PayloadLength];
        payload[0] = 1;
        payload[1] = (byte)token.Position.Phase;
        token.AccountId.TryWriteBytes(payload.AsSpan(2, 16));
        token.Position.Incarnation.TryWriteBytes(payload.AsSpan(18, 16));
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(34, 8), token.Position.AfterVersion);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(42, 8), token.Position.TargetVersion);
        (token.Position.AfterLibraryId ?? Guid.Empty).TryWriteBytes(payload.AsSpan(50, 16));
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), token.StartedAt.UtcTicks);
        return WebEncoders.Base64UrlEncode(Protector(token.AccountId).Protect(payload));
    }

    internal LibraryPullCursorStatus Decode(Guid account, string? encoded, out LibraryPullToken? token)
    {
        token = null;
        if (account == Guid.Empty || encoded is not { Length: > 0 and <= MaximumEncodedLength } ||
            encoded.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
            return LibraryPullCursorStatus.Invalid;
        byte[] envelope;
        try { envelope = WebEncoders.Base64UrlDecode(encoded); }
        catch (FormatException) { return LibraryPullCursorStatus.Invalid; }
        if (!string.Equals(WebEncoders.Base64UrlEncode(envelope), encoded, StringComparison.Ordinal))
            return LibraryPullCursorStatus.Invalid;
        byte[] payload;
        try { payload = Protector(account).Unprotect(envelope); }
        catch (CryptographicException) { return LibraryPullCursorStatus.Invalid; }
        if (payload.Length != PayloadLength || payload[0] != 1 || payload[1] > 1)
            return LibraryPullCursorStatus.Invalid;
        Guid boundAccount = new(payload.AsSpan(2, 16));
        Guid incarnation = new(payload.AsSpan(18, 16));
        long after = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(34, 8));
        long target = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(42, 8));
        Guid library = new(payload.AsSpan(50, 16));
        long ticks = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(66, 8));
        var phase = (LibraryPullPhase)payload[1];
        DateTimeOffset now = clock.GetUtcNow();
        if (boundAccount != account || incarnation == Guid.Empty || after < 0 || target < after ||
            ticks <= 0 || ticks > now.UtcTicks ||
            (phase == LibraryPullPhase.Baseline && after != target) ||
            (phase == LibraryPullPhase.Changes && library != Guid.Empty))
            return LibraryPullCursorStatus.Invalid;
        var started = new DateTimeOffset(ticks, TimeSpan.Zero);
        TimeSpan lifetime = phase == LibraryPullPhase.Baseline
            ? TimeSpan.FromMinutes(15) : TimeSpan.FromDays(policy.CursorLifetimeDays);
        if (now - started >= lifetime) return LibraryPullCursorStatus.Stale;
        token = new LibraryPullToken(account, new LibraryPullPosition(phase, incarnation, after, target,
            library == Guid.Empty ? null : library), started);
        return LibraryPullCursorStatus.Valid;
    }

    private IDataProtector Protector(Guid account) => protection.CreateProtector(Purpose, account.ToString("N"));
}
