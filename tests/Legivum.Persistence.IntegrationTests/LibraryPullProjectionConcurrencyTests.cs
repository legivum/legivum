using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryPullProjectionIntegrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Integration")]
    public async Task UncommittedFirstGrant_DoesNotBlockOrAllocateReaderState(bool commit)
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account, membership: false);
        await using NpgsqlConnection writer = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await writer.BeginTransactionAsync(CancellationToken);
        await using (NpgsqlCommand grant = CreateCommand(writer, """
            INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
            VALUES(@account,@library,'Viewer',now())
            """, ("account", account), ("library", library)))
        {
            grant.Transaction = transaction;
            await grant.ExecuteNonQueryAsync(CancellationToken);
        }
        LibraryPullPage baseline = await ReadAsync(account).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);
        Assert.Empty(baseline.Items);
        Assert.Equal(0L, baseline.NextPosition!.AfterVersion);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.account_library_sync_states"));
        if (commit) await transaction.CommitAsync(CancellationToken);
        else await transaction.RollbackAsync(CancellationToken);
        LibraryPullPage caughtUp = await ReadAsync(account, baseline.NextPosition);
        Assert.True(caughtUp.IsCaughtUp);
        Assert.Equal(commit ? 1 : 0, caughtUp.Items.Count);
        Assert.Equal(commit ? 1L : 0L, caughtUp.NextPosition!.AfterVersion);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PurgeAfterMetadataSnapshot_CannotHideTheRemovalFromThatPage()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        Guid incarnation = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        await ExecuteSqlAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", library));
        await ExecuteSqlAsync("UPDATE libraries.library_change_journal SET occurred_at=now()-interval '36 days'");
        var position = new LibraryPullPosition(LibraryPullPhase.Changes, incarnation, 1, 2);
        await using NpgsqlConnection barrier = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await barrier.BeginTransactionAsync(CancellationToken);
        await using (var blockPage = new NpgsqlCommand("LOCK TABLE libraries.libraries IN ACCESS EXCLUSIVE MODE", barrier, transaction))
            await blockPage.ExecuteNonQueryAsync(CancellationToken);
        Task<LibraryPullPage> reading = ReadAsync(account, position);
        bool released = false;
        try
        {
            await WaitForPageBarrierAsync(barrier.ProcessID);
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            Assert.Equal(1, (await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
                .RunBatchAsync(null, DateTimeOffset.UtcNow, CancellationToken)).Deleted);
            Assert.Equal(2L, await ScalarAsync<long>("SELECT purged_through_version FROM libraries.account_library_sync_states"));
            await transaction.CommitAsync(CancellationToken);
            released = true;
        }
        finally
        {
            if (!released) await transaction.RollbackAsync(System.Threading.CancellationToken.None);
            await reading;
        }
        LibraryPullPage beforePurge = await reading;
        Assert.False(beforePurge.IsStale);
        Assert.Null(Assert.Single(beforePurge.Items).Library);
        Assert.True(beforePurge.IsCaughtUp);
        Assert.True((await ReadAsync(account, position)).IsStale);
    }

    private async Task WaitForPageBarrierAsync(int blocker)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        while (!await ScalarAsync<bool>("""
            SELECT EXISTS(SELECT 1 FROM pg_stat_activity
              WHERE @blocker = ANY(pg_blocking_pids(pid)) AND query LIKE '%journal.version >%')
            """, ("blocker", blocker)))
            await Task.Delay(TimeSpan.FromMilliseconds(10), budget.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CancellationWhilePageIsBlocked_ReleasesTheReadTransaction()
    {
        Guid account = await SeedAccountAsync();
        await SeedLibraryAsync(account);
        Guid incarnation = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        await using NpgsqlConnection barrier = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await barrier.BeginTransactionAsync(CancellationToken);
        await using (var block = new NpgsqlCommand("LOCK TABLE libraries.libraries IN ACCESS EXCLUSIVE MODE", barrier, transaction))
            await block.ExecuteNonQueryAsync(CancellationToken);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        Task<LibraryPullPage> reading = scope.ServiceProvider.GetRequiredService<ILibraryPullReader>()
            .ReadAsync(new LibraryPullQuery(account, 100,
                new LibraryPullPosition(LibraryPullPhase.Changes, incarnation, 0, 1)), cancel.Token);
        try
        {
            await WaitForPageBarrierAsync(barrier.ProcessID);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
            Assert.False(await ScalarAsync<bool>("""
                SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE @blocker=ANY(pg_blocking_pids(pid)))
                """, ("blocker", barrier.ProcessID)));
        }
        finally
        {
            await cancel.CancelAsync();
            await transaction.RollbackAsync(System.Threading.CancellationToken.None);
        }
        Assert.Single((await ReadAsync(account)).Items);
    }
}
