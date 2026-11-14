using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibrarySyncRetentionIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task SchemaConstraints_RejectInvalidFloorAndStreamIdentities()
    {
        Guid account = await SeedAccountAsync();
        await SeedLibraryAsync(account);
        string[] invalid =
        [
            "UPDATE libraries.account_library_sync_states SET purged_through_version=-1",
            "UPDATE libraries.account_library_sync_states SET purged_through_version=current_version+1",
            "UPDATE libraries.library_sync_stream SET singleton=FALSE",
            "UPDATE libraries.library_sync_stream SET incarnation='00000000-0000-0000-0000-000000000000'",
        ];
        foreach (string sql in invalid)
        {
            PostgresException failure = await Assert.ThrowsAsync<PostgresException>(() => ExecuteSqlAsync(sql));
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        }
        PostgresException duplicate = await Assert.ThrowsAsync<PostgresException>(() => ExecuteSqlAsync(
            "INSERT INTO libraries.library_sync_stream (singleton) VALUES (TRUE)"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal(0L, await ReadFloorAsync(account));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_sync_stream"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UpgradeAndDownUp_PreserveMembershipJournalAndCounterButRetireOldIncarnations()
    {
        Guid account = await SeedAccountAsync();
        Guid library = await SeedLibraryAsync(account);
        await ExecuteSqlAsync("UPDATE libraries.library_memberships SET role='Viewer' WHERE account_id=@account",
            ("account", account));
        Guid original = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        string before = await ScalarAsync<string>(PreservationSql);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("20261113145249_MembershipChangeJournal", CancellationToken);
        Assert.True(await ScalarAsync<bool>("SELECT to_regclass('libraries.library_sync_stream') IS NULL"));
        Assert.Equal(0L, await ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.columns WHERE table_schema='libraries'
              AND table_name='account_library_sync_states' AND column_name='purged_through_version'
            """));
        Assert.Equal(before, await ScalarAsync<string>(PreservationSql));
        await migrator.MigrateAsync(cancellationToken: CancellationToken);
        Assert.NotEqual(original, await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream"));
        Assert.Equal(before, await ScalarAsync<string>(PreservationSql));
        Assert.Equal(0L, await ReadFloorAsync(account));
        Assert.Equal("Viewer", await ScalarAsync<string>(
            "SELECT role FROM libraries.library_memberships WHERE library_id=@library", ("library", library)));
    }

    private const string PreservationSql = """
        SELECT concat_ws('|',
            (SELECT string_agg(account_id::text || ':' || current_version, ',' ORDER BY account_id)
             FROM libraries.account_library_sync_states),
            (SELECT string_agg(account_id::text || ':' || library_id::text || ':' || version || ':' || state || ':' || occurred_at::text,
                              ',' ORDER BY account_id,library_id) FROM libraries.library_change_journal),
            (SELECT string_agg(library_id::text || ':' || account_id::text || ':' || role || ':' || joined_at::text,
                              ',' ORDER BY library_id,account_id) FROM libraries.library_memberships))
        """;
}
