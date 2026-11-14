using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibrarySyncRetentionIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task TwoWorkers_SkipAnUncommittedCleanupAndAdvanceAnotherAccount()
    {
        Guid first = await SeedAccountAsync(Guid.Parse("11111111-1111-7111-8111-111111111111"));
        Guid second = await SeedAccountAsync(Guid.Parse("22222222-2222-7222-8222-222222222222"));
        await SeedExpiredBatchAsync(1, Now.AddDays(-36), first);
        await SeedExpiredBatchAsync(1, Now.AddDays(-36), second);
        await using AsyncServiceScope firstScope = Services.CreateAsyncScope();
        var context = firstScope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
        Assert.Equal(1, (await firstScope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken)).Deleted);
        await using AsyncServiceScope secondScope = Services.CreateAsyncScope();
        LibrarySyncCleanupProgress result = await secondScope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(1, result.Deleted);
        Assert.Equal(second, result.Resume);
        Assert.Equal(0L, await ReadFloorAsync(first));
        Assert.Equal(2L, await ReadFloorAsync(second));
        await transaction.RollbackAsync(CancellationToken);
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM libraries.library_change_journal WHERE account_id=@account", ("account", first)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PurgeBeforeRegrant_HoldsTheAccountUntilFloorAndDeletionCommitTogether()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-36));
        await using AsyncServiceScope cleanupScope = Services.CreateAsyncScope();
        var context = cleanupScope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
        Assert.Equal(1, (await cleanupScope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken)).Deleted);
        int blocker = await BackendPidAsync((NpgsqlConnection)context.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction());
        await using NpgsqlConnection writer = await OpenConnectionAsync();
        int waiter = await BackendPidAsync(writer);
        await using NpgsqlCommand regrant = CreateCommand(writer, """
            INSERT INTO libraries.library_memberships (account_id,library_id,role,joined_at)
            VALUES (@account,@library,'Viewer',now());
            """, ("account", account), ("library", library));
        Task<int> writing = regrant.ExecuteNonQueryAsync(CancellationToken);
        bool committed = false;
        try
        {
            await WaitForBlockingAsync(waiter, blocker);
            Assert.Equal(0L, await ReadFloorAsync(account));
            await transaction.CommitAsync(CancellationToken);
            committed = true;
        }
        finally
        {
            if (!committed) await transaction.RollbackAsync(System.Threading.CancellationToken.None);
            await writing;
        }
        Assert.Equal(2L, await ReadFloorAsync(account));
        Assert.Equal(3L, await ScalarAsync<long>(
            "SELECT version FROM libraries.library_change_journal WHERE account_id=@account AND state='Upserted'",
            ("account", account)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RegrantBeforePurge_SkipsTheLockedAccountAndNeverDeletesItsNewSignal()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-36));
        await using NpgsqlConnection writer = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await writer.BeginTransactionAsync(CancellationToken);
        await using (NpgsqlCommand regrant = CreateCommand(writer, """
            INSERT INTO libraries.library_memberships (account_id,library_id,role,joined_at)
            VALUES (@account,@library,'Viewer',now());
            """, ("account", account), ("library", library)))
        {
            regrant.Transaction = transaction;
            await regrant.ExecuteNonQueryAsync(CancellationToken);
        }
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        Assert.Equal(0, (await retention.RunBatchAsync(null, Now, CancellationToken)).Deleted);
        Assert.Equal(0L, await ReadFloorAsync(account));
        await transaction.CommitAsync(CancellationToken);
        Assert.Equal(0, (await retention.RunBatchAsync(null, Now, CancellationToken)).Deleted);
        Assert.Equal(3L, await ScalarAsync<long>(
            "SELECT version FROM libraries.library_change_journal WHERE account_id=@account AND state='Upserted'",
            ("account", account)));
    }

    private async Task<int> BackendPidAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return (int)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    private async Task WaitForBlockingAsync(int waiter, int blocker)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        while (!await ScalarAsync<bool>("SELECT @blocker = ANY(pg_blocking_pids(@waiter))",
            ("blocker", blocker), ("waiter", waiter)))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), budget.Token);
        }
    }
}
