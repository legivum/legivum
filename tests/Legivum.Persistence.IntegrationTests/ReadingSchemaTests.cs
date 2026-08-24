using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Reading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class ReadingSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_OnFreshDatabase_EnforcesPersonalReadingHistoryInvariants()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            ["attempts", "progress_observations", "readings", "sessions"],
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
                JOIN pg_class AS target_table ON target_table.oid = constraint_record.confrelid
                JOIN pg_namespace AS target_schema ON target_schema.oid = target_table.relnamespace
                WHERE constraint_record.contype = 'f'
                  AND source_schema.nspname = 'reading'
                  AND target_schema.nspname <> 'reading';
                """,
                timeout.Token));

        Guid accountId = Guid.CreateVersion7();
        Guid workId = Guid.CreateVersion7();
        Guid readingId = Guid.CreateVersion7();
        await InsertReadingAsync(
            connectionString,
            readingId,
            accountId,
            workId,
            timeout.Token);

        await AssertConstraintAsync(
            connectionString,
            "ux_readings_account_work",
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'Duplicate', NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("account_id", accountId),
            ("work_id", workId));

        Guid attemptId = Guid.CreateVersion7();
        await InsertAttemptAsync(
            connectionString,
            attemptId,
            readingId,
            "Reading",
            null,
            timeout.Token);
        await AssertConstraintAsync(
            connectionString,
            "ux_reading_attempts_one_open",
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, revision, created_at, updated_at)
            VALUES (@id, @reading_id, 'Paused', CURRENT_DATE, 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("reading_id", readingId));
        await AssertConstraintAsync(
            connectionString,
            "ck_reading_attempts_dates",
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, revision, created_at, updated_at)
            VALUES (@id, @reading_id, 'Completed', CURRENT_DATE, 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("reading_id", readingId));

        await ExecuteAsync(
            connectionString,
            "UPDATE reading.attempts SET trashed_at = NOW(), updated_at = NOW() WHERE id = @id;",
            timeout.Token,
            ("id", attemptId));
        Guid replacementAttemptId = Guid.CreateVersion7();
        await InsertAttemptAsync(
            connectionString,
            replacementAttemptId,
            readingId,
            "Paused",
            null,
            timeout.Token);
        await AssertConstraintAsync(
            connectionString,
            "ux_reading_attempts_one_open",
            "UPDATE reading.attempts SET trashed_at = NULL, updated_at = NOW() WHERE id = @id;",
            timeout.Token,
            ("id", attemptId));

        await InsertProgressAsync(
            connectionString,
            attemptId,
            1,
            "Percent",
            50.5m,
            timeout.Token);
        await AssertConstraintAsync(
            connectionString,
            "ux_progress_observations_attempt_ordinal",
            ProgressInsertSql,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("attempt_id", attemptId),
            ("ordinal", 1),
            ("unit", "Page"),
            ("value", 51m));
        await AssertConstraintAsync(
            connectionString,
            "ck_progress_observations_value",
            ProgressInsertSql,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("attempt_id", attemptId),
            ("ordinal", 2),
            ("unit", "Percent"),
            ("value", 100.001m));
    }

    private const string ProgressInsertSql =
        """
        INSERT INTO reading.progress_observations
            (id, attempt_id, ordinal, unit, value, occurred_at, recorded_at)
        VALUES (@id, @attempt_id, @ordinal, @unit, @value, NOW(), NOW());
        """;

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
        return services.BuildServiceProvider();
    }

    private static async Task<string[]> ReadTablesAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'reading'
            ORDER BY table_name;
            """,
            connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var tables = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(reader.GetString(0));
        }
        return [.. tables];
    }

    private static Task InsertReadingAsync(
        string connectionString,
        Guid id,
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'The Republic', NOW(), NOW());
            """,
            cancellationToken,
            ("id", id),
            ("account_id", accountId),
            ("work_id", workId));

    private static Task InsertAttemptAsync(
        string connectionString,
        Guid id,
        Guid readingId,
        string status,
        DateOnly? finishedOn,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, finished_on, revision, created_at, updated_at)
            VALUES (@id, @reading_id, @status, CURRENT_DATE, @finished_on, 1, NOW(), NOW());
            """,
            cancellationToken,
            ("id", id),
            ("reading_id", readingId),
            ("status", status),
            ("finished_on", finishedOn));

    private static Task InsertProgressAsync(
        string connectionString,
        Guid attemptId,
        int ordinal,
        string unit,
        decimal value,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            ProgressInsertSql,
            cancellationToken,
            ("id", Guid.CreateVersion7()),
            ("attempt_id", attemptId),
            ("ordinal", ordinal),
            ("unit", unit),
            ("value", value));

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
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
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
