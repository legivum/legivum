using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class SyncSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string PreviousMigration = "20260827070822_PublicVisibilityFoundation";
    private const string Fingerprint =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string OtherFingerprint =
        "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

    private const string ReceiptInsertSql =
        """
        INSERT INTO sync.operation_receipts
            (account_id, operation_id, kind, request_fingerprint, outcome, resulting_revision, created_at)
        VALUES (@account_id, @operation_id, @kind, @request_fingerprint, @outcome, @resulting_revision, NOW());
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_OnFreshDatabase_EnforcesAccountScopedReceiptInvariants()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            ["operation_receipts"],
            await ReadTablesAsync(connectionString, timeout.Token));
        Assert.Equal(
            0,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM pg_constraint AS constraint_record
                JOIN pg_class AS source_table ON source_table.oid = constraint_record.conrelid
                JOIN pg_namespace AS source_schema ON source_schema.oid = source_table.relnamespace
                WHERE constraint_record.contype = 'f'
                  AND source_schema.nspname = 'sync';
                """,
                timeout.Token));

        // The receipt must stay a bounded outcome record: no payload, result,
        // token or user-authored column may exist.
        Assert.Equal(
            [
                "account_id",
                "created_at",
                "kind",
                "operation_id",
                "outcome",
                "request_fingerprint",
                "resulting_revision",
            ],
            await ReadColumnsAsync(connectionString, timeout.Token));

        Guid accountId = Guid.CreateVersion7();
        Guid operationId = Guid.CreateVersion7();
        await InsertReceiptAsync(
            connectionString,
            accountId,
            operationId,
            "Applied",
            4,
            Fingerprint,
            timeout.Token);

        await AssertConstraintAsync(
            connectionString,
            "pk_sync_operation_receipts",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", accountId),
            ("operation_id", operationId),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", OtherFingerprint),
            ("outcome", "Applied"),
            ("resulting_revision", 5L));

        // The same operation identifier belongs to exactly one account scope,
        // so another account reusing it is an independent receipt.
        await InsertReceiptAsync(
            connectionString,
            Guid.CreateVersion7(),
            operationId,
            "Applied",
            1,
            Fingerprint,
            timeout.Token);

        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_identity",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.Empty),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "Applied"),
            ("resulting_revision", 1L));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_identity",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.NewGuid()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "Applied"),
            ("resulting_revision", 1L));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_kind",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV2"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "Applied"),
            ("resulting_revision", 1L));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_request_fingerprint",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint.ToUpperInvariant()),
            ("outcome", "Applied"),
            ("resulting_revision", 1L));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_request_fingerprint",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", "not-a-canonical-fingerprint"),
            ("outcome", "Applied"),
            ("resulting_revision", 1L));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_outcome",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "Forbidden"),
            ("resulting_revision", null));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_result",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "Applied"),
            ("resulting_revision", null));
        await AssertConstraintAsync(
            connectionString,
            "ck_sync_operation_receipts_result",
            ReceiptInsertSql,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()),
            ("operation_id", Guid.CreateVersion7()),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", Fingerprint),
            ("outcome", "RevisionConflict"),
            ("resulting_revision", 3L));

        await InsertReceiptAsync(
            connectionString,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "RevisionConflict",
            null,
            Fingerprint,
            timeout.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_FromPreviousRelease_AddsReceiptsAndPreservesReadingData()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
            var migrator = context.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration, timeout.Token);
        }

        Guid readingId = Guid.CreateVersion7();
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'The Republic', NOW(), NOW());
            """,
            timeout.Token,
            ("id", readingId),
            ("account_id", Guid.CreateVersion7()),
            ("work_id", Guid.CreateVersion7()));

        Assert.Equal(
            0,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM information_schema.schemata WHERE schema_name = 'sync';",
                timeout.Token));

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            ["operation_receipts"],
            await ReadTablesAsync(connectionString, timeout.Token));
        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM reading.readings WHERE id = @id;",
                timeout.Token,
                ("id", readingId)));

        await InsertReceiptAsync(
            connectionString,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "Applied",
            2,
            Fingerprint,
            timeout.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReceiptLookup_WithTenThousandAccountRows_UsesCompositePrimaryKey()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = Guid.CreateVersion7();
        Guid operationId = Guid.CreateVersion7();
        await InsertReceiptAsync(
            connectionString,
            accountId,
            operationId,
            "Applied",
            2,
            Fingerprint,
            timeout.Token);
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO sync.operation_receipts
                (account_id, operation_id, kind, request_fingerprint, outcome,
                 resulting_revision, created_at)
            SELECT @account_id, uuidv7(), 'ReadingProgressV1',
                   @request_fingerprint, 'Applied', 2, NOW()
            FROM generate_series(1, 9999);
            ANALYZE sync.operation_receipts;
            """,
            timeout.Token,
            ("account_id", accountId),
            ("request_fingerprint", Fingerprint));

        string plan = string.Join(
            '\n',
            await ReadTextColumnAsync(
                connectionString,
                """
                EXPLAIN (ANALYZE, BUFFERS)
                SELECT resulting_revision
                FROM sync.operation_receipts
                WHERE account_id = @account_id AND operation_id = @operation_id;
                """,
                timeout.Token,
                ("account_id", accountId),
                ("operation_id", operationId)));
        Assert.Contains("Index Scan using pk_sync_operation_receipts", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Seq Scan", plan, StringComparison.Ordinal);
    }

    private static PostgreSqlContainer CreateDatabase() =>
        new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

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
        services.AddPlanningModule();
        services.AddIntakePersistence();
        services.AddSyncModule();
        services.AddMediaModule();
        return services.BuildServiceProvider();
    }

    private static Task<string[]> ReadTablesAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        ReadTextColumnAsync(
            connectionString,
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'sync'
            ORDER BY table_name;
            """,
            cancellationToken);

    private static Task<string[]> ReadColumnsAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        ReadTextColumnAsync(
            connectionString,
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = 'sync' AND table_name = 'operation_receipts'
            ORDER BY column_name;
            """,
            cancellationToken);

    private static async Task<string[]> ReadTextColumnAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }
        return [.. values];
    }

    private static Task InsertReceiptAsync(
        string connectionString,
        Guid accountId,
        Guid operationId,
        string outcome,
        long? resultingRevision,
        string requestFingerprint,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            ReceiptInsertSql,
            cancellationToken,
            ("account_id", accountId),
            ("operation_id", operationId),
            ("kind", "ReadingProgressV1"),
            ("request_fingerprint", requestFingerprint),
            ("outcome", outcome),
            ("resulting_revision", resultingRevision));

    private static async Task AssertConstraintAsync(
        string connectionString,
        string constraintName,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        PostgresException error = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connectionString, sql, cancellationToken, parameters));
        Assert.Equal(constraintName, error.ConstraintName);
    }

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        object? result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
