using System.Buffers.Binary;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Sync.Features;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class LibraryPullCursorCodecTests
{
    private readonly Guid account = Guid.NewGuid();
    private readonly Guid stream = Guid.NewGuid();
    private readonly MutableClock clock = new();
    private readonly EphemeralDataProtectionProvider keys = new();

    [Theory]
    [InlineData(LibraryPullPhase.Baseline)]
    [InlineData(LibraryPullPhase.Changes)]
    public void RoundTrip_PreservesFullPrecisionPositionsAndUtcLineage(LibraryPullPhase phase)
    {
        var position = new LibraryPullPosition(phase, stream, 9007199254740993L, 9007199254740993L,
            phase == LibraryPullPhase.Baseline ? Guid.NewGuid() : null);
        var token = new LibraryPullToken(account, position, clock.GetUtcNow());
        LibraryPullCursorCodec codec = Codec();
        string encoded = codec.Encode(token);
        Assert.True(encoded.Length <= LibraryPullCursorCodec.MaximumEncodedLength);
        Assert.Equal(LibraryPullCursorStatus.Valid, codec.Decode(account, encoded, out LibraryPullToken? decoded));
        Assert.Equal(token, decoded);
    }

    [Fact]
    public void ForeignAccountAndDifferentKeyRing_AreIndistinguishableFromTampering()
    {
        LibraryPullCursorCodec codec = Codec();
        string token = Encode();
        AssertInvalid(codec, Guid.NewGuid(), token);
        AssertInvalid(new LibraryPullCursorCodec(new EphemeralDataProtectionProvider(), Policy(), clock), account, token);
        char replacement = token[20] == 'A' ? 'B' : 'A';
        AssertInvalid(codec, account, token[..20] + replacement + token[21..]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("a=")]
    [InlineData("a/b")]
    [InlineData("a+b")]
    [InlineData("abc def")]
    [InlineData("abc\ndef")]
    [InlineData("abc%2Fdef")]
    [InlineData("☃")]
    public void MalformedTransport_IsInvalid(string? candidate) => AssertInvalid(Codec(), account, candidate);

    [Fact]
    public void OversizeAndNoncanonicalTransport_AreInvalid()
    {
        AssertInvalid(Codec(), account, new string('A', LibraryPullCursorCodec.MaximumEncodedLength + 1));
        string valid = Encode();
        AssertInvalid(Codec(), account, valid + "=");
        AssertInvalid(Codec(), account, " " + valid);
        AssertInvalid(Codec(), account, valid + "\n");
    }

    [Theory]
    [InlineData("version")]
    [InlineData("phase")]
    [InlineData("account")]
    [InlineData("stream")]
    [InlineData("after")]
    [InlineData("target")]
    [InlineData("baseline-range")]
    [InlineData("changes-library")]
    [InlineData("zero-time")]
    [InlineData("negative-time")]
    [InlineData("future-time")]
    [InlineData("overflow-time")]
    [InlineData("truncated")]
    [InlineData("trailing")]
    public void AuthenticButUnknownOrImpossiblePayload_IsInvalidBeforeAgeClassification(string mutation)
    {
        IDataProtector protector = Protector();
        byte[] payload = protector.Unprotect(WebEncoders.Base64UrlDecode(Encode()));
        switch (mutation)
        {
            case "version": payload[0] = 2; break;
            case "phase": payload[1] = 2; break;
            case "account": Guid.NewGuid().TryWriteBytes(payload.AsSpan(2, 16)); break;
            case "stream": payload.AsSpan(18, 16).Clear(); break;
            case "after": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(34, 8), -1); break;
            case "target": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(42, 8), 1); break;
            case "baseline-range": payload[1] = 0; break;
            case "changes-library": Guid.NewGuid().TryWriteBytes(payload.AsSpan(50, 16)); break;
            case "zero-time": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), 0); break;
            case "negative-time": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), -1); break;
            case "future-time": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), clock.GetUtcNow().UtcTicks + 1); break;
            case "overflow-time": BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), long.MaxValue); break;
            case "truncated": payload = payload[..^1]; break;
            case "trailing": payload = [.. payload, 0]; break;
        }
        AssertInvalid(Codec(), account, WebEncoders.Base64UrlEncode(protector.Protect(payload)));
    }

    [Theory]
    [InlineData(LibraryPullPhase.Baseline, 15)]
    [InlineData(LibraryPullPhase.Changes, 43200)]
    public void ExactLifetimeBoundary_IsStaleAndBacklogDoesNotRenewLineage(LibraryPullPhase phase, int minutes)
    {
        LibraryPullCursorCodec codec = Codec();
        DateTimeOffset started = clock.GetUtcNow();
        var token = new LibraryPullToken(account, new LibraryPullPosition(phase, stream, 2, 2), started);
        string encoded = codec.Encode(token);
        clock.Now = started.AddMinutes(minutes).AddTicks(-1);
        Assert.Equal(LibraryPullCursorStatus.Valid, codec.Decode(account, encoded, out _));
        clock.Now = started.AddMinutes(minutes);
        Assert.Equal(LibraryPullCursorStatus.Stale, codec.Decode(account, encoded, out LibraryPullToken? decoded));
        Assert.Null(decoded);
        // Re-encoding a backlog position keeps the original server timestamp.
        string backlog = codec.Encode(token with { Position = token.Position with { AfterVersion = 1 } });
        if (phase == LibraryPullPhase.Changes)
            Assert.Equal(LibraryPullCursorStatus.Stale, codec.Decode(account, backlog, out _));
    }

    [Fact]
    public void CurrentPolicyShrink_IsAppliedToPreviouslyIssuedCursor()
    {
        string token = Encode();
        clock.Now = clock.Now.AddDays(8);
        Assert.Equal(LibraryPullCursorStatus.Valid, Codec().Decode(account, token, out _));
        var shortened = new LibraryPullCursorCodec(keys, new LibrarySyncPolicy(7, 7, 7), clock);
        Assert.Equal(LibraryPullCursorStatus.Stale, shortened.Decode(account, token, out _));
    }

    [Fact]
    public void ArbitraryUntrustedAndAuthenticBytes_NeverEscapeAsAnException()
    {
        var random = new Random(92314);
        LibraryPullCursorCodec codec = Codec();
        for (int length = 0; length < 512; length++)
        {
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);
            AssertInvalid(codec, account, WebEncoders.Base64UrlEncode(bytes));
            AssertInvalid(codec, account, WebEncoders.Base64UrlEncode(Protector().Protect(bytes)));
        }
    }

    [Fact]
    public void PersistentKeyRing_RestartAcceptsCursorAndDifferentApplicationRejectsIt()
    {
        string path = Path.Combine(Path.GetTempPath(), "legivum-pull-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            IDataProtectionProvider first = DataProtectionProvider.Create(new DirectoryInfo(path),
                options => options.SetApplicationName("Legivum"));
            var writer = new LibraryPullCursorCodec(first, Policy(), clock);
            string token = writer.Encode(new LibraryPullToken(account,
                new LibraryPullPosition(LibraryPullPhase.Changes, stream, 2, 3), clock.GetUtcNow()));
            IDataProtectionProvider restarted = DataProtectionProvider.Create(new DirectoryInfo(path),
                options => options.SetApplicationName("Legivum"));
            Assert.Equal(LibraryPullCursorStatus.Valid,
                new LibraryPullCursorCodec(restarted, Policy(), clock).Decode(account, token, out _));
            IDataProtectionProvider other = DataProtectionProvider.Create(new DirectoryInfo(path),
                options => options.SetApplicationName("Other"));
            AssertInvalid(new LibraryPullCursorCodec(other, Policy(), clock), account, token);
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
    }

    private string Encode() => Codec().Encode(new LibraryPullToken(account,
        new LibraryPullPosition(LibraryPullPhase.Changes, stream, 2, 3), clock.GetUtcNow()));
    private static LibrarySyncPolicy Policy() => new(30, 30, 35);
    private LibraryPullCursorCodec Codec() => new(keys, Policy(), clock);
    private IDataProtector Protector() => keys.CreateProtector(LibraryPullCursorCodec.Purpose, account.ToString("N"));
    private static void AssertInvalid(LibraryPullCursorCodec codec, Guid account, string? candidate)
    {
        Assert.Equal(LibraryPullCursorStatus.Invalid, codec.Decode(account, candidate, out LibraryPullToken? token));
        Assert.Null(token);
    }

    private sealed class MutableClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 11, 14, 1, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
