using System.Buffers.Binary;
using Legivum.Modules.Sync.Features.LibraryPull;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class LibraryPullCursorCodecTests
{
    private static readonly Guid AccountId =
        Guid.Parse("0198f3c2-1c40-7b7a-9a1e-3f5c7d2b4e60");
    private static readonly Guid LibraryId =
        Guid.Parse("0198f3c2-1c40-7b7a-9a1e-3f5c7d2b4e61");
    private static readonly DateTimeOffset Now =
        new(2026, 8, 31, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Baseline_RoundTripsExactAccountPhaseAndPosition()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var expected = new LibraryPullBaselineCursor(
            AccountId,
            AnchorVersion: 42,
            AfterLibraryId: LibraryId,
            IssuedAtUtc: Now.AddMinutes(-2));

        string token = codec.EncodeBaseline(expected);
        LibraryPullCursorDecodeResult decoded = codec.Decode(AccountId, token);

        Assert.Equal(LibraryPullCursorDecodeStatus.Valid, decoded.Status);
        Assert.Equal(LibraryPullCursorPhase.Baseline, decoded.Phase);
        Assert.Equal(expected, decoded.Baseline);
        Assert.Null(decoded.Changes);
        Assert.All(token, character =>
            Assert.True(IsBase64UrlCharacter(character)));
    }

    [Fact]
    public void Baseline_WithoutAfterLibrary_RoundTrips()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var expected = new LibraryPullBaselineCursor(AccountId, 0, null, Now);

        LibraryPullCursorDecodeResult decoded = codec.Decode(
            AccountId,
            codec.EncodeBaseline(expected));

        Assert.Equal(LibraryPullCursorDecodeStatus.Valid, decoded.Status);
        Assert.Equal(expected, decoded.Baseline);
    }

    [Fact]
    public void Changes_RoundTripsExactAccountPhaseAndFixedTarget()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var expected = new LibraryPullChangesCursor(
            AccountId,
            AfterVersion: 17,
            TargetVersion: 29,
            LineageStartedAtUtc: Now.AddDays(-2));

        string token = codec.EncodeChanges(expected);
        LibraryPullCursorDecodeResult decoded = codec.Decode(AccountId, token);

        Assert.Equal(LibraryPullCursorDecodeStatus.Valid, decoded.Status);
        Assert.Equal(LibraryPullCursorPhase.Changes, decoded.Phase);
        Assert.Equal(expected, decoded.Changes);
        Assert.Null(decoded.Baseline);
    }

    [Fact]
    public void Baseline_ImmediatelyBeforeFifteenMinutes_RemainsValid()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var cursor = new LibraryPullBaselineCursor(
            AccountId,
            1,
            null,
            Now - LibraryPullCursorCodec.BaselineLifetime + TimeSpan.FromTicks(1));

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Valid,
            codec.Decode(AccountId, codec.EncodeBaseline(cursor)).Status);
    }

    [Fact]
    public void Baseline_AtFifteenMinutes_IsGenericInvalid()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var cursor = new LibraryPullBaselineCursor(
            AccountId,
            1,
            null,
            Now - LibraryPullCursorCodec.BaselineLifetime);

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, codec.EncodeBaseline(cursor)).Status);
    }

    [Fact]
    public void Changes_ImmediatelyBeforeThirtyDays_RemainsValid()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var cursor = new LibraryPullChangesCursor(
            AccountId,
            2,
            8,
            Now - LibraryPullCursorCodec.ChangeLineageLifetime + TimeSpan.FromTicks(1));

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Valid,
            codec.Decode(AccountId, codec.EncodeChanges(cursor)).Status);
    }

    [Fact]
    public void Changes_AtThirtyDays_IsStale()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var cursor = new LibraryPullChangesCursor(
            AccountId,
            2,
            8,
            Now - LibraryPullCursorCodec.ChangeLineageLifetime);

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Stale,
            codec.Decode(AccountId, codec.EncodeChanges(cursor)).Status);
    }

    [Fact]
    public void ExpiredChangesCursor_FromAnotherAccount_IsInvalidRatherThanStale()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var cursor = new LibraryPullChangesCursor(
            AccountId,
            2,
            8,
            Now - LibraryPullCursorCodec.ChangeLineageLifetime);

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(Guid.CreateVersion7(), codec.EncodeChanges(cursor)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cursor_WithFutureTimestamp_IsInvalid(bool baseline)
    {
        LibraryPullCursorCodec codec = CreateCodec();
        string token = baseline
            ? codec.EncodeBaseline(new LibraryPullBaselineCursor(
                AccountId,
                1,
                null,
                Now.AddTicks(1)))
            : codec.EncodeChanges(new LibraryPullChangesCursor(
                AccountId,
                1,
                1,
                Now.AddTicks(1)));

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, token).Status);
    }

    [Fact]
    public void TamperedCursor_IsInvalid()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        string token = codec.EncodeBaseline(new LibraryPullBaselineCursor(
            AccountId,
            1,
            null,
            Now));
        char replacement = token[^1] == 'A' ? 'B' : 'A';
        string tampered = token[..^1] + replacement;

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, tampered).Status);
    }

    [Fact]
    public void TruncatedCursor_IsInvalid()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        string token = codec.EncodeBaseline(new LibraryPullBaselineCursor(
            AccountId,
            1,
            null,
            Now));

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, token[..^1]).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not+base64url")]
    [InlineData("padding=")]
    [InlineData("white space")]
    public void NonCanonicalTransport_IsInvalid(string token)
    {
        LibraryPullCursorCodec codec = CreateCodec();

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, token).Status);
    }

    [Fact]
    public void OversizedTransport_IsRejectedBeforeUnprotect()
    {
        LibraryPullCursorCodec codec = CreateCodec();

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, new string('A', LibraryPullCursorCodec.MaximumTokenLength + 1)).Status);
    }

    [Fact]
    public void RandomUrlSafeInputs_AreInvalidAndNeverThrow()
    {
        LibraryPullCursorCodec codec = CreateCodec();
        var random = new Random(8675309);
        const string alphabet =
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

        for (int sample = 0; sample < 250; sample++)
        {
            int length = random.Next(1, 512);
            string token = string.Create(length, (random, alphabet), static (span, state) =>
            {
                for (int index = 0; index < span.Length; index++)
                {
                    span[index] = state.alphabet[state.random.Next(state.alphabet.Length)];
                }
            });

            Assert.Equal(
                LibraryPullCursorDecodeStatus.Invalid,
                codec.Decode(AccountId, token).Status);
        }
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 1, 1)]
    [InlineData(1, 99, 1)]
    public void AuthenticatedPayload_WithInvalidVersionOrPhase_IsInvalid(
        int formatVersion,
        int phase,
        int payloadLengthDelta)
    {
        var provider = new EphemeralDataProtectionProvider();
        LibraryPullCursorCodec codec = CreateCodec(provider);
        byte[] payload = new byte[LibraryPullCursorCodec.BaselinePayloadLength + payloadLengthDelta];
        payload[0] = (byte)formatVersion;
        payload[1] = (byte)phase;
        AccountId.TryWriteBytes(payload.AsSpan(2, 16), bigEndian: true, out _);
        string token = Protect(provider, AccountId, payload);

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, token).Status);
    }

    [Fact]
    public void AuthenticatedPayload_WithMismatchedEmbeddedAccount_IsInvalid()
    {
        var provider = new EphemeralDataProtectionProvider();
        LibraryPullCursorCodec codec = CreateCodec(provider);
        byte[] payload = new byte[LibraryPullCursorCodec.BaselinePayloadLength];
        payload[0] = LibraryPullCursorCodec.FormatVersion;
        payload[1] = (byte)LibraryPullCursorPhase.Baseline;
        Guid.CreateVersion7().TryWriteBytes(payload.AsSpan(2, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(18, 8), 1);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(43, 8), Now.UtcTicks);

        Assert.Equal(
            LibraryPullCursorDecodeStatus.Invalid,
            codec.Decode(AccountId, Protect(provider, AccountId, payload)).Status);
    }

    [Fact]
    public void Encode_RejectsInvalidCursorState()
    {
        LibraryPullCursorCodec codec = CreateCodec();

        Assert.Throws<ArgumentException>(() => codec.EncodeBaseline(
            new LibraryPullBaselineCursor(Guid.Empty, 1, null, Now)));
        Assert.Throws<ArgumentOutOfRangeException>(() => codec.EncodeBaseline(
            new LibraryPullBaselineCursor(AccountId, -1, null, Now)));
        Assert.Throws<ArgumentException>(() => codec.EncodeBaseline(
            new LibraryPullBaselineCursor(AccountId, 1, Guid.Empty, Now)));
        Assert.Throws<ArgumentException>(() => codec.EncodeChanges(
            new LibraryPullChangesCursor(AccountId, 5, 4, Now)));
        Assert.Throws<ArgumentException>(() => codec.EncodeChanges(
            new LibraryPullChangesCursor(AccountId, 1, 1, Now.ToOffset(TimeSpan.FromHours(3)))));
    }

    private static LibraryPullCursorCodec CreateCodec(
        IDataProtectionProvider? provider = null) =>
        new(provider ?? new EphemeralDataProtectionProvider(), new FixedTimeProvider(Now));

    private static string Protect(
        IDataProtectionProvider provider,
        Guid actorAccountId,
        byte[] payload)
    {
        IDataProtector protector = provider.CreateProtector(
            LibraryPullCursorCodec.ProtectionPurpose,
            LibraryPullCursorCodec.ProtectionPurposeVersion,
            actorAccountId.ToString("N"));
        return WebEncoders.Base64UrlEncode(protector.Protect(payload));
    }

    private static bool IsBase64UrlCharacter(char character) =>
        character is >= 'A' and <= 'Z' or
            >= 'a' and <= 'z' or
            >= '0' and <= '9' or '-' or '_';

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
