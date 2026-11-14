using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibrarySyncRetentionIntegrationTests : LibrarySyncIntegrationTest
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FreshMigration_CreatesAnIncarnationAndPreservesTheCaptureCounter()
    {
        Guid incarnation = await ScalarAsync<Guid>(
            "SELECT incarnation FROM libraries.library_sync_stream WHERE singleton");
        Assert.NotEqual(Guid.Empty, incarnation);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_sync_stream"));
        Guid account = await SeedAccountAsync();
        await SeedLibraryAsync(account);
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account",
            ("account", account)));
        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT purged_through_version FROM libraries.account_library_sync_states WHERE account_id = @account",
            ("account", account)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cleanup_PreservesLiveAndUnexpiredSignalsAndAdvancesTheDurableFloor()
    {
        Guid account = await SeedAccountAsync();
        Guid expired = await SeedLibraryAsync(account);
        Guid recent = await SeedLibraryAsync(account);
        await SeedLibraryAsync(account);
        await RemoveAsync(account, expired, Now.AddDays(-36));
        await RemoveAsync(account, recent, Now.AddDays(-34));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        LibrarySyncCleanupProgress result = await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken);
        Assert.Equal(1, result.Deleted);
        Assert.Equal(4L, await ReadFloorAsync(account));
        Assert.Equal(5L, await ScalarAsync<long>(
            "SELECT current_version FROM libraries.account_library_sync_states WHERE account_id=@account", ("account", account)));
        Assert.Equal(2L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal WHERE state='Upserted'"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FailedFloorUpdate_RollsBackTheRemovedRowDeletion()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-36));
        await ExecuteSqlAsync("""
            ALTER TABLE libraries.account_library_sync_states
            ADD CONSTRAINT fixture_floor_failure CHECK (purged_through_version = 0);
            """);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        PostgresException failure = await Assert.ThrowsAsync<PostgresException>(() =>
            scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>().RunBatchAsync(null, Now, CancellationToken));
        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal(0L, await ReadFloorAsync(account));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ExplicitRollback_RestoresFloorAndJournalTogether()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await RemoveAsync(account, library, Now.AddDays(-36));
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
        Assert.Equal(1, (await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
            .RunBatchAsync(null, Now, CancellationToken)).Deleted);
        Assert.Equal(0L, await ReadFloorAsync(account));
        await transaction.RollbackAsync(CancellationToken);
        Assert.Equal(0L, await ReadFloorAsync(account));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
    }

    private Task<long> ReadFloorAsync(Guid account) => ScalarAsync<long>(
        "SELECT purged_through_version FROM libraries.account_library_sync_states WHERE account_id=@account", ("account", account));

    private Task RemoveAsync(Guid account, Guid library, DateTimeOffset occurredAt) => ExecuteSqlAsync("""
        DELETE FROM libraries.library_memberships WHERE account_id=@account AND library_id=@library;
        UPDATE libraries.library_change_journal SET occurred_at=@occurred WHERE account_id=@account AND library_id=@library;
        """, ("account", account), ("library", library), ("occurred", occurredAt));
}
