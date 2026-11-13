using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibrarySyncRetentionIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task BatchLimitAndWrap_ProcessTheRemainderWithoutDeletingUpserts()
    {
        Guid account = await SeedExpiredBatchAsync(501, Now.AddDays(-36));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        LibrarySyncCleanupProgress first = await retention.RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(500, first.Deleted);
        Assert.InRange(first.Scanned, 1, 500);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
        LibrarySyncCleanupProgress wrap = await retention.RunBatchAsync(first.Resume, Now, CancellationToken);
        Assert.Null(wrap.Resume);
        Assert.Equal(0, wrap.Deleted);
        LibrarySyncCleanupProgress second = await retention.RunBatchAsync(wrap.Resume, Now, CancellationToken);
        Assert.Equal(1, second.Deleted);
        Assert.Equal(1002L, await ReadFloorAsync(account));
        LibrarySyncCleanupProgress end = await retention.RunBatchAsync(second.Resume, Now, CancellationToken);
        Assert.Null(end.Resume);
        Assert.Equal(0, end.Deleted);
        Guid newLibrary = await SeedLibraryAsync(account);
        await RemoveAsync(account, newLibrary, Now.AddDays(-37));
        Assert.Equal(1, (await retention.RunBatchAsync(end.Resume, Now, CancellationToken)).Deleted);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LockedAccountWithLargeBacklog_DoesNotStarveOtherAccounts()
    {
        Guid busy = await SeedAccountAsync(Guid.Parse("11111111-1111-7111-8111-111111111111"));
        Guid second = await SeedAccountAsync(Guid.Parse("22222222-2222-7222-8222-222222222222"));
        Guid third = await SeedAccountAsync(Guid.Parse("33333333-3333-7333-8333-333333333333"));
        await SeedExpiredBatchAsync(501, Now.AddDays(-38), busy);
        await SeedExpiredBatchAsync(1, Now.AddDays(-37), second);
        await SeedExpiredBatchAsync(1, Now.AddDays(-36), third);
        await using NpgsqlConnection blocked = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await blocked.BeginTransactionAsync(CancellationToken);
        await using (NpgsqlCommand command = CreateCommand(blocked,
            "SELECT account_id FROM libraries.account_library_sync_states WHERE account_id=@account FOR UPDATE",
            ("account", busy)))
        {
            command.Transaction = transaction;
            await command.ExecuteScalarAsync(CancellationToken);
        }
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        LibrarySyncCleanupProgress first = await retention.RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(2, first.Scanned);
        Assert.Equal(1, first.Deleted);
        Assert.Equal(2L, await ReadFloorAsync(second));
        LibrarySyncCleanupProgress last = await retention.RunBatchAsync(first.Resume, Now, CancellationToken);
        Assert.Equal(1, last.Deleted);
        Assert.Equal(2L, await ReadFloorAsync(third));
        Assert.Equal(501L, await ScalarAsync<long>(
            "SELECT count(*) FROM libraries.library_change_journal WHERE account_id=@account", ("account", busy)));
        await transaction.RollbackAsync(CancellationToken);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RegrantBeforeCleanup_ReplacesTheExpiredSignalAndPreservesTheFloor()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-36));
        await ExecuteSqlAsync("""
            INSERT INTO libraries.library_memberships (account_id,library_id,role,joined_at)
            VALUES (@account,@library,'Viewer',now());
            """, ("account", account), ("library", library));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        Assert.Equal(0, (await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken)).Deleted);
        Assert.Equal(0L, await ReadFloorAsync(account));
        Assert.Equal(3L, await ScalarAsync<long>(
            "SELECT version FROM libraries.library_change_journal WHERE account_id=@account AND state='Upserted'",
            ("account", account)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RetentionBoundary_IsConservativeAtTheExactCutoff()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-35));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        Assert.Equal(0, (await retention.RunBatchAsync(null, Now, CancellationToken)).Deleted);
        Assert.Equal(1, (await retention.RunBatchAsync(null, Now.AddTicks(10), CancellationToken)).Deleted);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task IneligibleAccountPrefix_IsBoundedBeforeTheExpiredFilter()
    {
        await ExecuteSqlAsync("""
            INSERT INTO libraries.account_library_sync_states (account_id,current_version,purged_through_version)
            SELECT ('00000000-0000-7000-8000-' || lpad(value::text,12,'0'))::uuid,2,2
            FROM generate_series(1,501) value;
            """);
        Guid account = await SeedAccountAsync(Guid.Parse("11111111-1111-7111-8111-111111111111"));
        await SeedExpiredBatchAsync(1, Now.AddDays(-36), account);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        LibrarySyncCleanupProgress first = await retention.RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(500, first.Scanned);
        Assert.Equal(0, first.Deleted);
        LibrarySyncCleanupProgress next = await retention.RunBatchAsync(first.Resume, Now, CancellationToken);
        Assert.Equal(2, next.Scanned);
        Assert.Equal(1, next.Deleted);
        Assert.Equal(2L, await ReadFloorAsync(account));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LargeAccountWithNewBackdatedRows_DoesNotDelayOtherAccountsUntilItsBacklogDrains()
    {
        Guid busy = await SeedAccountAsync(Guid.Parse("11111111-1111-7111-8111-111111111111"));
        Guid second = await SeedAccountAsync(Guid.Parse("22222222-2222-7222-8222-222222222222"));
        Guid third = await SeedAccountAsync(Guid.Parse("33333333-3333-7333-8333-333333333333"));
        await SeedExpiredBatchAsync(1001, Now.AddDays(-38), busy);
        await SeedExpiredBatchAsync(1, Now.AddDays(-37), second);
        await SeedExpiredBatchAsync(1, Now.AddDays(-36), third);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
        LibrarySyncCleanupProgress first = await retention.RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(500, first.Deleted);
        await RemoveAsync(busy, await SeedLibraryAsync(busy), Now.AddDays(-39));
        LibrarySyncCleanupProgress next = await retention.RunBatchAsync(first.Resume, Now, CancellationToken);
        Assert.Equal(2L, await ReadFloorAsync(second));
        await RemoveAsync(busy, await SeedLibraryAsync(busy), Now.AddDays(-39));
        await retention.RunBatchAsync(next.Resume, Now, CancellationToken);
        Assert.Equal(2L, await ReadFloorAsync(third));
        Assert.True(await ScalarAsync<long>(
            "SELECT count(*) FROM libraries.library_change_journal WHERE account_id=@account", ("account", busy)) > 0);
    }

    private async Task<Guid> SeedExpiredBatchAsync(int count, DateTimeOffset occurredAt, Guid? existingAccount = null)
    {
        Guid account = existingAccount ?? await SeedAccountAsync();
        await ExecuteSqlAsync("""
            WITH created AS (
                INSERT INTO libraries.libraries
                    (id,name,created_by_account_id,creation_request_id,created_at,updated_at)
                SELECT gen_random_uuid(),'Batch fixture',@account,gen_random_uuid(),now(),now()
                FROM generate_series(1,@count) RETURNING id
            )
            INSERT INTO libraries.library_memberships (account_id,library_id,role,joined_at)
            SELECT @account,id,'Editor',now() FROM created;
            DELETE FROM libraries.library_memberships WHERE account_id=@account;
            UPDATE libraries.library_change_journal SET occurred_at=@occurred WHERE account_id=@account;
            """, ("account", account), ("count", count), ("occurred", occurredAt));
        return account;
    }
}
