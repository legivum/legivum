using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryMembershipJournalIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task TrackedAndBulkEfWriters_CannotSkipCapture(bool bulk)
    {
        (Guid account, Guid library) = await SeedAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        IQueryable<LibraryMembership> query = context.Set<LibraryMembership>().Where(member => member.AccountId == account);
        if (bulk)
            Assert.Equal(1, await query.ExecuteUpdateAsync(update => update.SetProperty(member => member.Role, LibraryRole.Viewer), timeout.Token));
        else
        {
            LibraryMembership member = await query.SingleAsync(timeout.Token);
            member.ChangeRole(LibraryRole.Viewer);
            await context.SaveChangesAsync(timeout.Token);
        }
        await AssertStateAsync(account, library, 2, "Upserted");
        if (bulk)
            Assert.Equal(1, await query.ExecuteDeleteAsync(timeout.Token));
        else
        {
            context.Remove(await query.SingleAsync(timeout.Token));
            await context.SaveChangesAsync(timeout.Token);
        }
        await AssertStateAsync(account, library, 3, "Removed");
        context.Add(LibraryMembership.CreateInvited(library, account, LibraryRole.Editor, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync(timeout.Token);
        await AssertStateAsync(account, library, 4, "Upserted");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task TransactionAndSavepointRollback_RestoreMembershipWatermarkAndJournal(bool savepoint)
    {
        (Guid account, Guid library) = await SeedAsync();
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(timeout.Token);
        await using (NpgsqlCommand update = CreateCommand(connection,
            "UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account", ("account", account)))
            await update.ExecuteNonQueryAsync(timeout.Token);
        // Another transaction must still see the complete pre-change state.
        await AssertStateAsync(account, library, 1, "Upserted");
        if (savepoint) await transaction.SaveAsync("probe", timeout.Token);
        await using (NpgsqlCommand remove = CreateCommand(connection,
            "DELETE FROM libraries.library_memberships WHERE account_id = @account", ("account", account)))
            await remove.ExecuteNonQueryAsync(timeout.Token);
        if (savepoint)
        {
            await transaction.RollbackAsync("probe", timeout.Token);
            await using NpgsqlCommand current = CreateCommand(connection,
                "SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account", ("account", account));
            Assert.Equal(2L, await current.ExecuteScalarAsync(timeout.Token));
        }
        await transaction.RollbackAsync(timeout.Token);
        await AssertStateAsync(account, library, 1, "Upserted");
        Assert.Equal("Editor", await ScalarAsync<string>("SELECT role FROM libraries.library_memberships WHERE account_id = @account", ("account", account)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task JournalFailureAndVersionOverflow_RollBackTheSourceWrite(bool overflow)
    {
        (Guid account, Guid library) = await SeedAsync();
        if (overflow)
            await ExecuteAsync("UPDATE libraries.account_library_sync_states SET current_version = @maximum", ("maximum", long.MaxValue));
        else
            await ExecuteAsync("ALTER TABLE libraries.library_change_journal ADD CONSTRAINT reject_probe CHECK (version < 2)");
        PostgresException failure = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            "UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account", ("account", account)));
        Assert.Equal(overflow ? PostgresErrorCodes.NumericValueOutOfRange : PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal("Editor", await ScalarAsync<string>("SELECT role FROM libraries.library_memberships WHERE account_id = @account", ("account", account)));
        Assert.Equal(overflow ? long.MaxValue : 1L, await ScalarAsync<long>("SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account", ("account", account)));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT version FROM libraries.library_change_journal WHERE account_id = @account AND library_id = @library", ("account", account), ("library", library)));
    }

    [Theory]
    [InlineData("UPDATE libraries.library_memberships SET account_id = @other_account WHERE account_id = @account", "23514")]
    [InlineData("UPDATE libraries.library_memberships SET library_id = @other_library WHERE account_id = @account", "23514")]
    [InlineData("TRUNCATE libraries.library_memberships", "0A000")]
    [InlineData("TRUNCATE libraries.libraries CASCADE", "0A000")]
    [Trait("Category", "Integration")]
    public async Task IdentityAndTruncateBypasses_FailClosed(string sql, string sqlState)
    {
        (Guid account, Guid library) = await SeedAsync();
        (Guid otherAccount, Guid otherLibrary) = await SeedAsync(membership: false);
        PostgresException error = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(sql, ("account", account), ("other_account", otherAccount), ("other_library", otherLibrary)));
        Assert.Equal(sqlState, error.SqlState);
        await AssertStateAsync(account, library, 1, "Upserted");
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_memberships"));
        Assert.Equal(2L, await ScalarAsync<long>("SELECT count(*) FROM libraries.libraries"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CascadeRemoval_RetainsContentFreeSignalAndUnprivilegedFunction()
    {
        (Guid account, Guid library) = await SeedAsync();
        await ExecuteAsync("DELETE FROM libraries.libraries WHERE id = @library", ("library", library));
        await AssertStateAsync(account, library, 2, "Removed");
        Assert.Equal("account_id,library_id,version,state,occurred_at", await ScalarAsync<string>("""
            SELECT string_agg(column_name, ',' ORDER BY ordinal_position)
            FROM information_schema.columns
            WHERE table_schema = 'libraries' AND table_name = 'library_change_journal'
            """));
        Assert.False(await ScalarAsync<bool>("SELECT prosecdef FROM pg_proc WHERE oid = 'libraries.capture_membership_change()'::regprocedure"));
        Assert.Equal("search_path=pg_catalog", await ScalarAsync<string>("SELECT array_to_string(proconfig, ',') FROM pg_proc WHERE oid = 'libraries.capture_membership_change()'::regprocedure"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UpgradeAndDownUp_PreserveExistingMembershipsWithoutFabricatedBackfill()
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<LegivumDbContext>().GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, timeout.Token);
        (Guid account, Guid library) = await SeedAsync();
        DateTime joined = await ScalarAsync<DateTime>("SELECT joined_at FROM libraries.library_memberships WHERE account_id = @account", ("account", account));
        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
        Assert.Equal(joined, await ScalarAsync<DateTime>("SELECT joined_at FROM libraries.library_memberships WHERE account_id = @account", ("account", account)));
        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account", ("account", account));
        await AssertStateAsync(account, library, 1, "Upserted");
        await migrator.MigrateAsync(PreviousMigration, timeout.Token);
        Assert.Equal("Viewer", await ScalarAsync<string>("SELECT role FROM libraries.library_memberships WHERE account_id = @account", ("account", account)));
        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM libraries.account_library_sync_states"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_memberships"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Category", "Integration")]
    public async Task ConcurrentAccountChanges_SerializeCommitOrderAndReleaseOnRollback(bool existingState, bool commitFirst)
    {
        (Guid account, Guid library) = await SeedAsync(existingState);
        (Guid otherAccount, Guid otherLibrary) = await SeedAsync();
        if (existingState) await InsertMembershipAsync(account, otherLibrary);
        long before = existingState ? 2 : 0;
        await using NpgsqlConnection first = await OpenAsync();
        await using NpgsqlConnection second = await OpenAsync();
        await using NpgsqlTransaction firstTransaction = await first.BeginTransactionAsync(timeout.Token);
        await using NpgsqlTransaction secondTransaction = await second.BeginTransactionAsync(timeout.Token);
        string write = existingState
            ? "UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account AND library_id = @library"
            : "INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at) VALUES (@account, @library, 'Viewer', now())";
        await using (NpgsqlCommand command = CreateCommand(first, write, ("account", account), ("library", library)))
            Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
        await using NpgsqlCommand pendingCommand = CreateCommand(second, write, ("account", account), ("library", otherLibrary));
        Task<int> pending = pendingCommand.ExecuteNonQueryAsync(timeout.Token);
        using var observation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        observation.CancelAfter(TimeSpan.FromSeconds(10));
        // Observe an actual PostgreSQL lock dependency; timing alone is not proof.
        while (!await ScalarAsync<bool>("SELECT @holder = ANY(pg_blocking_pids(@waiter))", ("holder", first.ProcessID), ("waiter", second.ProcessID)))
            await Task.Delay(10, observation.Token);
        Assert.False(pending.IsCompleted);
        Assert.Equal(before, await ScalarAsync<long>("SELECT coalesce((SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account), 0)", ("account", account)));
        // A different account still progresses while both sessions hold work.
        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account", ("account", otherAccount));
        await AssertStateAsync(otherAccount, otherLibrary, 2, "Upserted");
        if (commitFirst) await firstTransaction.CommitAsync(timeout.Token);
        else await firstTransaction.RollbackAsync(timeout.Token);
        Assert.Equal(1, await pending);
        await secondTransaction.CommitAsync(timeout.Token);
        long final = before + (commitFirst ? 2 : 1);
        await AssertStateAsync(account, otherLibrary, final, "Upserted");
        Assert.Equal(commitFirst ? before + 1 : existingState ? 1L : 0L, await ScalarAsync<long>("SELECT coalesce((SELECT version FROM libraries.library_change_journal WHERE account_id = @account AND library_id = @library), 0)", ("account", account), ("library", library)));
    }
}
