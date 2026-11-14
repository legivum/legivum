using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryPullProjectionIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task BaselinePageChanges_ConvergeThroughMandatoryCatchUp()
    {
        Guid account = await SeedAccountAsync();
        Guid[] libraries = [await SeedLibraryAsync(account), await SeedLibraryAsync(account), await SeedLibraryAsync(account)];
        LibraryPullPage first = await ReadAsync(account, limit: 1);
        var applied = first.Items.ToDictionary(item => item.LibraryId, item => item.Library!);
        Guid removed = libraries.First(id => id != first.Items[0].LibraryId);
        await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", removed));
        Guid changed = libraries.Single(id => id != first.Items[0].LibraryId && id != removed);
        await ExecuteSqlAsync("UPDATE libraries.library_memberships SET role='Viewer' WHERE library_id=@library", ("library", changed));
        Guid granted = await SeedLibraryAsync(account);
        LibraryPullPage page = first;
        int requests = 0;
        do
        {
            Assert.True(++requests <= 12, "A finite change set must finish catching up.");
            page = await ReadAsync(account, page.NextPosition, 1);
            foreach (LibraryPullItem item in page.Items)
            {
                if (item.Library is null) applied.Remove(item.LibraryId);
                else applied[item.LibraryId] = item.Library;
            }
        } while (!page.IsCaughtUp);
        Assert.Equal(3, applied.Count);
        Assert.False(applied.ContainsKey(removed));
        Assert.Equal("Viewer", applied[changed].Role);
        Assert.True(applied.ContainsKey(granted));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PurgedHistoryAndRestoredVersionBounds_AreStaleInBothPhases()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        Guid incarnation = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", library));
        await ExecuteSqlAsync("UPDATE libraries.library_change_journal SET occurred_at=now()-interval '36 days'");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
            Assert.Equal(1, (await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
                .RunBatchAsync(null, now, CancellationToken)).Deleted);
        LibraryPullPosition[] stale =
        [
            new(LibraryPullPhase.Baseline, incarnation, 1, 1),
            new(LibraryPullPhase.Changes, incarnation, 1, 2),
            new(LibraryPullPhase.Baseline, incarnation, 3, 3),
            new(LibraryPullPhase.Changes, incarnation, 3, 3),
            new(LibraryPullPhase.Changes, incarnation, 2, 3),
            new(LibraryPullPhase.Changes, Guid.NewGuid(), 2, 2),
        ];
        foreach (LibraryPullPosition position in stale)
        {
            LibraryPullPage result = await ReadAsync(account, position);
            Assert.True(result.IsStale);
            Assert.Empty(result.Items);
            Assert.Null(result.NextPosition);
            Assert.False(result.IsCaughtUp);
        }
        // A longer cursor lifetime cannot undo the durable floor left by a shorter policy.
        Assert.Equal(2L, await ScalarAsync<long>("SELECT purged_through_version FROM libraries.account_library_sync_states"));
        LibraryPullPage fresh = await ReadAsync(account);
        Assert.False(fresh.IsStale);
        Assert.True((await ReadAsync(account, fresh.NextPosition)).IsCaughtUp);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BaselineToCatchUp_DetectsRemovalPurgedBetweenRequests()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        LibraryPullPage baseline = await ReadAsync(account);
        await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", library));
        await ExecuteSqlAsync("UPDATE libraries.library_change_journal SET occurred_at=now()-interval '36 days'");
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, DateTimeOffset.UtcNow, CancellationToken);
        Assert.True((await ReadAsync(account, baseline.NextPosition)).IsStale);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MaximumPage_IsBoundedAndVersionsRemainFullPrecision()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await ExecuteSqlAsync("UPDATE libraries.account_library_sync_states SET current_version=9007199254740992");
        await ExecuteSqlAsync("UPDATE libraries.library_memberships SET role='Viewer' WHERE library_id=@library", ("library", library));
        LibraryPullPage baseline = await ReadAsync(account, limit: 500);
        Assert.Equal(9007199254740993L, Assert.Single(baseline.Items).Version);
        foreach (int limit in new[] { 0, 501, int.MaxValue })
            await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(account, limit: limit));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FiveHundredItemCap_UsesLookaheadAndKeysetWithoutDuplicates()
    {
        Guid account = await SeedAccountAsync();
        await ExecuteSqlAsync("""
            WITH created AS (
                INSERT INTO libraries.libraries(id,name,created_by_account_id,creation_request_id,created_at,updated_at)
                SELECT gen_random_uuid(),'Bounded fixture',@account,gen_random_uuid(),now(),now()
                FROM generate_series(1,501) RETURNING id
            )
            INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
            SELECT @account,id,'Viewer',now() FROM created;
            """, ("account", account));
        LibraryPullPage first = await ReadAsync(account, limit: 500);
        Assert.Equal(500, first.Items.Count);
        Assert.Equal(LibraryPullPhase.Baseline, first.NextPosition!.Phase);
        LibraryPullPage last = await ReadAsync(account, first.NextPosition, 500);
        Assert.Single(last.Items);
        Assert.Equal(501, first.Items.Concat(last.Items).Select(item => item.LibraryId).Distinct().Count());
        Assert.Equal(LibraryPullPhase.Changes, last.NextPosition!.Phase);
        Assert.True(last.HasMore);
        Assert.True((await ReadAsync(account, last.NextPosition)).IsCaughtUp);

        var start = new LibraryPullPosition(LibraryPullPhase.Changes, first.NextPosition.Incarnation, 0, 501);
        LibraryPullPage changes = await ReadAsync(account, start, 500);
        Assert.Equal(500, changes.Items.Count);
        Assert.Equal(500L, changes.NextPosition!.AfterVersion);
        LibraryPullPage end = await ReadAsync(account, changes.NextPosition, 500);
        Assert.Equal(501L, Assert.Single(end.Items).Version);
        Assert.True(end.IsCaughtUp);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MissingStream_FailsClosedWithoutAllocatingOrServingMetadata()
    {
        Guid account = await SeedAccountAsync();
        await SeedLibraryAsync(account);
        await ExecuteSqlAsync("DELETE FROM libraries.library_sync_stream");
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(account));
        Assert.Equal("The library sync stream is unavailable.", failure.Message);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_sync_stream"));
    }
}
