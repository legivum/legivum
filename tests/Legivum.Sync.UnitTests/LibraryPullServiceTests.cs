using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Sync.Features.LibraryPull;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class LibraryPullServiceTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now =
        new(2026, 8, 31, 19, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task FinalBaseline_RequiresASeparateCatchUpBeforeGrantingLease()
    {
        var reader = new StubReader
        {
            Anchor = 3,
            BaselinePage = new LibraryPullBaselinePage([], false, null),
            ChangePage = new LibraryPullChangePage([], false, null),
        };
        reader.CurrentVersions.Enqueue(5);
        reader.CurrentVersions.Enqueue(5);
        (LibraryPullService service, LibraryPullCursorCodec codec) = CreateService(reader);

        LibraryPullResult baseline = await service.PullAsync(
            AccountId,
            100,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(LibraryPullCursorPhase.Baseline, baseline.Phase);
        Assert.Null(baseline.OfflineAccessExpiresAtUtc);
        LibraryPullCursorDecodeResult catchUpCursor = codec.Decode(
            AccountId,
            baseline.NextCursor);
        Assert.Equal(3, catchUpCursor.Changes!.Value.AfterVersion);
        Assert.Equal(5, catchUpCursor.Changes.Value.TargetVersion);

        LibraryPullResult caughtUp = await service.PullAsync(
            AccountId,
            100,
            baseline.NextCursor,
            TestContext.Current.CancellationToken);

        Assert.Equal(LibraryPullCursorPhase.Changes, caughtUp.Phase);
        Assert.Equal(Now + LibraryPullService.OfflineLeaseLifetime, caughtUp.OfflineAccessExpiresAtUtc);
        Assert.Single(reader.ChangeCalls);
        Assert.Equal((3L, 5L), reader.ChangeCalls[0]);
    }

    [Fact]
    public async Task ContinuedBaseline_PreservesAnchorAndIssuedTime()
    {
        Guid lastLibraryId = Guid.CreateVersion7();
        var reader = new StubReader
        {
            Anchor = 7,
            BaselinePage = new LibraryPullBaselinePage(
                [Projection(lastLibraryId, 2)],
                true,
                lastLibraryId),
        };
        (LibraryPullService service, LibraryPullCursorCodec codec) = CreateService(reader);

        LibraryPullResult result = await service.PullAsync(
            AccountId,
            1,
            null,
            TestContext.Current.CancellationToken);

        LibraryPullBaselineCursor next = codec.Decode(AccountId, result.NextCursor).Baseline!.Value;
        Assert.Equal(7, next.AnchorVersion);
        Assert.Equal(lastLibraryId, next.AfterLibraryId);
        Assert.Equal(Now, next.IssuedAtUtc);
        Assert.Empty(reader.CurrentVersions);
    }

    [Fact]
    public async Task ChangePage_WithMoreRows_KeepsFixedTargetAndAdvancesToEmittedVersion()
    {
        var reader = new StubReader
        {
            ChangePage = new LibraryPullChangePage(
                [RemovedChange(Guid.CreateVersion7(), 3)],
                true,
                3),
        };
        (LibraryPullService service, LibraryPullCursorCodec codec) = CreateService(reader);
        string cursor = codec.EncodeChanges(new LibraryPullChangesCursor(
            AccountId,
            0,
            10,
            Now.AddDays(-2)));

        LibraryPullResult result = await service.PullAsync(
            AccountId,
            1,
            cursor,
            TestContext.Current.CancellationToken);

        LibraryPullChangesCursor next = codec.Decode(AccountId, result.NextCursor).Changes!.Value;
        Assert.Equal(3, next.AfterVersion);
        Assert.Equal(10, next.TargetVersion);
        Assert.Equal(Now.AddDays(-2), next.LineageStartedAtUtc);
        Assert.Null(result.OfflineAccessExpiresAtUtc);
        Assert.Empty(reader.CurrentVersions);
    }

    [Fact]
    public async Task ExhaustedTarget_DoesNotJumpCursorToNewerLiveWatermark()
    {
        var reader = new StubReader
        {
            ChangePage = new LibraryPullChangePage([], false, null),
        };
        reader.CurrentVersions.Enqueue(12);
        (LibraryPullService service, LibraryPullCursorCodec codec) = CreateService(reader);
        DateTimeOffset lineage = Now.AddDays(-3);
        string cursor = codec.EncodeChanges(new LibraryPullChangesCursor(
            AccountId,
            3,
            10,
            lineage));

        LibraryPullResult result = await service.PullAsync(
            AccountId,
            100,
            cursor,
            TestContext.Current.CancellationToken);

        LibraryPullChangesCursor next = codec.Decode(AccountId, result.NextCursor).Changes!.Value;
        Assert.Equal(10, next.AfterVersion);
        Assert.Equal(10, next.TargetVersion);
        Assert.Equal(lineage, next.LineageStartedAtUtc);
        Assert.Null(result.OfflineAccessExpiresAtUtc);
    }

    private static (LibraryPullService Service, LibraryPullCursorCodec Codec) CreateService(
        StubReader reader)
    {
        var timeProvider = new FixedTimeProvider(Now);
        var codec = new LibraryPullCursorCodec(
            new EphemeralDataProtectionProvider(),
            timeProvider);
        return (new LibraryPullService(reader, codec, timeProvider), codec);
    }

    private static LibraryPullProjection Projection(Guid libraryId, long version) =>
        new(
            libraryId,
            "Library",
            null,
            false,
            "Viewer",
            Now.AddDays(-2),
            Now.AddDays(-1),
            version);

    private static LibraryPullChange RemovedChange(Guid libraryId, long version) =>
        new(
            libraryId,
            version,
            LibraryPullChangeKind.Removed,
            Now,
            Now.AddDays(35),
            null);

    private sealed class StubReader : ILibraryPullProjectionReader
    {
        internal long Anchor { get; init; }

        internal LibraryPullBaselinePage BaselinePage { get; init; } =
            new([], false, null);

        internal LibraryPullChangePage ChangePage { get; init; } =
            new([], false, null);

        internal Queue<long> CurrentVersions { get; } = new();

        internal List<(long After, long Target)> ChangeCalls { get; } = [];

        public Task<long> CaptureAnchorAsync(
            Guid accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Anchor);

        public Task<long> ReadCurrentVersionAsync(
            Guid accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(CurrentVersions.Dequeue());

        public Task<LibraryPullBaselinePage> ReadBaselineAsync(
            Guid accountId,
            long anchorVersion,
            Guid? afterLibraryId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult(BaselinePage);

        public Task<LibraryPullChangePage> ReadChangesAsync(
            Guid accountId,
            long afterVersion,
            long targetVersion,
            int limit,
            CancellationToken cancellationToken)
        {
            ChangeCalls.Add((afterVersion, targetVersion));
            return Task.FromResult(ChangePage);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
