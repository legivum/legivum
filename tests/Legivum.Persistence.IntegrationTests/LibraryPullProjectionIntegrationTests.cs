using Legivum.Modules.Libraries.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryPullProjectionIntegrationTests : LibrarySyncIntegrationTest
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task EmptyBaseline_RequiresCatchUpAndNeverAllocatesAccountState()
    {
        Guid account = await SeedAccountAsync();
        LibraryPullPage baseline = await ReadAsync(account);
        Assert.False(baseline.IsStale);
        Assert.Equal(LibraryPullPhase.Baseline, baseline.Phase);
        Assert.Empty(baseline.Items);
        Assert.True(baseline.HasMore);
        Assert.False(baseline.IsCaughtUp);
        Assert.Equal(LibraryPullPhase.Changes, baseline.NextPosition!.Phase);
        LibraryPullPage caughtUp = await ReadAsync(account, baseline.NextPosition);
        Assert.True(caughtUp.IsCaughtUp);
        Assert.False(caughtUp.HasMore);
        Assert.Empty(caughtUp.Items);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.account_library_sync_states"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LegacyMembershipWithoutJournal_IsVersionZeroAndDoesNotCreateState()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await ExecuteSqlAsync("DELETE FROM libraries.library_change_journal; DELETE FROM libraries.account_library_sync_states");
        LibraryPullPage baseline = await ReadAsync(account);
        LibraryPullItem item = Assert.Single(baseline.Items);
        Assert.Equal(library, item.LibraryId);
        Assert.Equal(0L, item.Version);
        Assert.Equal("Editor", item.Library!.Role);
        Assert.Equal(0L, baseline.NextPosition!.AfterVersion);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.account_library_sync_states"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FirstCommittedGrant_AfterEmptyBaseline_IsDeliveredByMandatoryCatchUp()
    {
        Guid account = await SeedAccountAsync();
        LibraryPullPage baseline = await ReadAsync(account);
        Guid library = await SeedLibraryAsync(account);
        LibraryPullPage changes = await ReadAsync(account, baseline.NextPosition);
        Assert.Equal(library, Assert.Single(changes.Items).LibraryId);
        Assert.True(changes.IsCaughtUp);
        Assert.Equal(1L, changes.NextPosition!.AfterVersion);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FixedTarget_DoesNotConsumeCompactedRowsThatMovedToTheNextCycle()
    {
        Guid account = await SeedAccountAsync();
        Guid first = await SeedLibraryAsync(account);
        Guid second = await SeedLibraryAsync(account);
        Guid third = await SeedLibraryAsync(account);
        Guid incarnation = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        var start = new LibraryPullPosition(LibraryPullPhase.Changes, incarnation, 0, 3);
        LibraryPullPage page = await ReadAsync(account, start, 1);
        Assert.Equal(first, Assert.Single(page.Items).LibraryId);
        Assert.True(page.HasMore);
        Assert.False(page.IsCaughtUp);
        await ExecuteSqlAsync("UPDATE libraries.library_memberships SET role='Viewer' WHERE library_id=@library",
            ("library", second));
        await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", third));
        LibraryPullPage emptyTarget = await ReadAsync(account, page.NextPosition, 1);
        Assert.Empty(emptyTarget.Items);
        Assert.Equal(3L, emptyTarget.NextPosition!.AfterVersion);
        Assert.True(emptyTarget.HasMore);
        Assert.False(emptyTarget.IsCaughtUp);
        LibraryPullPage next = await ReadAsync(account, emptyTarget.NextPosition, 1);
        Assert.Equal(4L, Assert.Single(next.Items).Version);
        Assert.Equal("Viewer", next.Items[0].Library!.Role);
        Assert.Equal(5L, next.NextPosition!.TargetVersion);
        await ExecuteSqlAsync("UPDATE libraries.library_memberships SET role='Editor' WHERE library_id=@library",
            ("library", second));
        LibraryPullPage removal = await ReadAsync(account, next.NextPosition, 1);
        LibraryPullItem removed = Assert.Single(removal.Items);
        Assert.Equal(third, removed.LibraryId);
        Assert.Null(removed.Library);
        Assert.Equal(5L, removal.NextPosition!.AfterVersion);
        Assert.True(removal.HasMore);
        LibraryPullPage final = await ReadAsync(account, removal.NextPosition, 1);
        Assert.Equal(6L, Assert.Single(final.Items).Version);
        Assert.True(final.IsCaughtUp);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OtherAccountsAndPublicVisibility_NeverGrantReadAccess()
    {
        Guid owner = await SeedAccountAsync();
        Guid outsider = await SeedAccountAsync();
        await SeedLibraryAsync(owner);
        await ExecuteSqlAsync("UPDATE libraries.libraries SET is_visible_on_profile=TRUE");
        LibraryPullPage baseline = await ReadAsync(outsider);
        Assert.Empty(baseline.Items);
        Assert.Empty((await ReadAsync(outsider, baseline.NextPosition)).Items);
    }

    private async Task<LibraryPullPage> ReadAsync(Guid account, LibraryPullPosition? position = null, int limit = 100)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILibraryPullReader>()
            .ReadAsync(new LibraryPullQuery(account, limit, position), CancellationToken);
    }
}
