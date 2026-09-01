using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Features.Sync;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibrarySyncCleanupIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private static readonly DateTimeOffset Now = new(2030, 4, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RunBatch_DeletesRemovedAtExpiryBoundary_ButPreservesEarlierAndUpsertedRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer container = await StartDatabaseAsync(timeout.Token);
        string connectionString = container.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = await SeedAccountAsync(connectionString, timeout.Token);
        Guid notYetExpiredId = await SeedJournalAsync(
            connectionString,
            accountId,
            "Removed",
            Now - LibrarySyncMutationWriter.TombstoneRetention + TimeSpan.FromSeconds(1),
            Now + TimeSpan.FromSeconds(1),
            timeout.Token);
        Guid expiresNowId = await SeedJournalAsync(
            connectionString,
            accountId,
            "Removed",
            Now - LibrarySyncMutationWriter.TombstoneRetention,
            Now,
            timeout.Token);
        Guid upsertedId = await SeedJournalAsync(
            connectionString,
            accountId,
            "Upserted",
            Now - TimeSpan.FromDays(100),
            expiresAt: null,
            timeout.Token);

        LibrarySyncCleanupResult result = await RunCleanupAsync(services, timeout.Token);

        Assert.Equal(1, result.DeletedCount);
        Assert.Equal(500, result.BatchLimit);
        Assert.True(await JournalExistsAsync(connectionString, accountId, notYetExpiredId, timeout.Token));
        Assert.False(await JournalExistsAsync(connectionString, accountId, expiresNowId, timeout.Token));
        Assert.True(await JournalExistsAsync(connectionString, accountId, upsertedId, timeout.Token));

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RunCleanupAsync(services, cancelled.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RunBatch_DeletesAtMostFiveHundredRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer container = await StartDatabaseAsync(timeout.Token);
        string connectionString = container.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = await SeedAccountAsync(connectionString, timeout.Token);
        await SeedJournalBatchAsync(connectionString, accountId, 501, timeout.Token);

        LibrarySyncCleanupResult first = await RunCleanupAsync(services, timeout.Token);

        Assert.Equal(500, first.DeletedCount);
        Assert.Equal(500, first.BatchLimit);
        Assert.Equal(1, await CountJournalAsync(connectionString, timeout.Token));

        LibrarySyncCleanupResult second = await RunCleanupAsync(services, timeout.Token);
        Assert.Equal(1, second.DeletedCount);
        Assert.Equal(0, await CountJournalAsync(connectionString, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConcurrentWorkers_ClaimDistinctRowsWithoutDuplicateDeletion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer container = await StartDatabaseAsync(timeout.Token);
        string connectionString = container.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = await SeedAccountAsync(connectionString, timeout.Token);
        await SeedJournalBatchAsync(connectionString, accountId, 750, timeout.Token);

        Task<LibrarySyncCleanupResult> first = RunCleanupAsync(services, timeout.Token);
        Task<LibrarySyncCleanupResult> second = RunCleanupAsync(services, timeout.Token);
        LibrarySyncCleanupResult[] results = await Task.WhenAll(first, second);

        Assert.Equal(750, results.Sum(result => result.DeletedCount));
        Assert.All(results, result => Assert.InRange(result.DeletedCount, 0, 500));
        Assert.Equal(0, await CountJournalAsync(connectionString, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CleanupSkippingLockedRemovedRow_DoesNotDeleteConcurrentRegrant()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer container = await StartDatabaseAsync(timeout.Token);
        string connectionString = container.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = await SeedAccountAsync(connectionString, timeout.Token);
        Guid libraryId = await SeedJournalAsync(
            connectionString,
            accountId,
            "Removed",
            Now - LibrarySyncMutationWriter.TombstoneRetention,
            Now,
            timeout.Token);

        await using var regrantConnection = new NpgsqlConnection(connectionString);
        await regrantConnection.OpenAsync(timeout.Token);
        await using NpgsqlTransaction regrant = await regrantConnection.BeginTransactionAsync(timeout.Token);
        await ExecuteAsync(
            regrantConnection,
            regrant,
            """
            SELECT 1
            FROM libraries.library_change_journal
            WHERE account_id = @account_id AND library_id = @library_id
            FOR UPDATE;
            """,
            timeout.Token,
            ("account_id", accountId),
            ("library_id", libraryId));

        LibrarySyncCleanupResult cleanup = await RunCleanupAsync(services, timeout.Token);
        Assert.Equal(0, cleanup.DeletedCount);

        await ExecuteAsync(
            regrantConnection,
            regrant,
            """
            UPDATE libraries.library_change_journal
            SET state = 'Upserted', version = version + 1,
                occurred_at = @now, removed_expires_at = NULL
            WHERE account_id = @account_id AND library_id = @library_id;
            """,
            timeout.Token,
            ("now", Now),
            ("account_id", accountId),
            ("library_id", libraryId));
        await regrant.CommitAsync(timeout.Token);

        Assert.Equal(
            "Upserted",
            await ReadJournalStateAsync(connectionString, accountId, libraryId, timeout.Token));
        LibrarySyncCleanupResult afterRegrant = await RunCleanupAsync(services, timeout.Token);
        Assert.Equal(0, afterRegrant.DeletedCount);
        Assert.True(await JournalExistsAsync(connectionString, accountId, libraryId, timeout.Token));
    }

    private static async Task<LibrarySyncCleanupResult> RunCleanupAsync(
        ServiceProvider services,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var cleanup = new LibrarySyncCleanupService(
            scope.ServiceProvider.GetRequiredService<LegivumDbContext>(),
            new FixedTimeProvider(Now));
        return await cleanup.RunBatchAsync(cancellationToken);
    }

    private static async Task<PostgreSqlContainer> StartDatabaseAsync(CancellationToken cancellationToken)
    {
        PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(cancellationToken);
        return database;
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = connectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLegivumPersistence(configuration);
        services.AddIdentityAccessModule();
        services.AddCatalogModule();
        services.AddLibrariesModule();
        services.AddReadingModule();
        services.AddSyncModule();
        return services.BuildServiceProvider();
    }

    private static async Task<Guid> SeedAccountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        Guid accountId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            transaction: null,
            """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, @username, upper(@username), 'Active', FALSE,
                 @security_stamp, @now, @now);
            """,
            cancellationToken,
            ("id", accountId),
            ("username", "Cleanup" + Guid.NewGuid().ToString("N")[..12]),
            ("security_stamp", Guid.NewGuid()),
            ("now", Now));
        return accountId;
    }

    private static async Task<Guid> SeedJournalAsync(
        string connectionString,
        Guid accountId,
        string state,
        DateTimeOffset occurredAt,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken)
    {
        Guid libraryId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            transaction: null,
            """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@library_id, 'Cleanup fixture', @account_id, @request_id, @now, @now);
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES (@account_id, @library_id, @state, 1, @occurred_at, @expires_at);
            """,
            cancellationToken,
            ("library_id", libraryId),
            ("account_id", accountId),
            ("request_id", Guid.CreateVersion7()),
            ("now", Now),
            ("state", state),
            ("occurred_at", occurredAt),
            ("expires_at", expiresAt ?? (object)DBNull.Value));
        return libraryId;
    }

    private static async Task SeedJournalBatchAsync(
        string connectionString,
        Guid accountId,
        int count,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            transaction: null,
            """
            WITH source AS (
                SELECT generate_series(1, @count) AS ordinal
            ), libraries AS (
                INSERT INTO libraries.libraries
                    (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
                SELECT md5('cleanup-library-' || ordinal)::uuid,
                       'Cleanup fixture ' || ordinal,
                       @account_id,
                       md5('cleanup-request-' || ordinal)::uuid,
                       @now,
                       @now
                FROM source
                RETURNING id
            )
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            SELECT @account_id, id, 'Removed', row_number() OVER (ORDER BY id),
                   @occurred_at, @now
            FROM libraries;
            """,
            cancellationToken,
            ("count", count),
            ("account_id", accountId),
            ("now", Now),
            ("occurred_at", Now - LibrarySyncMutationWriter.TombstoneRetention));
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> JournalExistsAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM libraries.library_change_journal WHERE account_id = @account_id AND library_id = @library_id);",
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("library_id", libraryId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<long> CountJournalAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM libraries.library_change_journal;",
            connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<string> ReadJournalStateAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT state FROM libraries.library_change_journal WHERE account_id = @account_id AND library_id = @library_id;",
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("library_id", libraryId);
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
