using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class ReadingSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string MigrationBeforeQuarterStars =
        "20261227101416_EditionSeriesAndHeight";

    private const string PreviousMigration = "20260817210749_LocalCatalogMetadataEditing";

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
            ["attempts", "notes", "progress_observations", "ratings", "readings", "sessions"],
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

        (string Name, object? Value)[] Rating(int quarterStars) =>
        [
            ("id", Guid.CreateVersion7()),
            ("account_id", accountId),
            ("work_id", workId),
            ("quarter_stars", (short)quarterStars),
        ];
        foreach (int outside in new[] { 0, 21 })
        {
            await AssertConstraintAsync(
                connectionString,
                "ck_reading_ratings_quarter_stars",
                RatingInsertSql,
                timeout.Token,
                Rating(outside));
        }
        await ExecuteAsync(connectionString, RatingInsertSql, timeout.Token, Rating(5));
        await AssertConstraintAsync(
            connectionString,
            "ux_reading_ratings_account_work",
            RatingInsertSql,
            timeout.Token,
            Rating(6));

        (string Name, object? Value)[] Note(string? quote, string? text, int? page) =>
        [
            ("id", Guid.CreateVersion7()),
            ("account_id", accountId),
            ("work_id", workId),
            ("quote", quote),
            ("text", text),
            ("page", page),
        ];
        await AssertConstraintAsync(
            connectionString, "ck_reading_notes_content", NoteInsertSql, timeout.Token, Note(null, null, 1));
        await AssertConstraintAsync(
            connectionString, "ck_reading_notes_page", NoteInsertSql, timeout.Token, Note(null, "x", 0));
        await ExecuteAsync(connectionString, NoteInsertSql, timeout.Token, Note("x", null, null));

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
                (id, reading_id, status, finished_on, finished_year, revision, created_at, updated_at)
            VALUES (@id, @reading_id, 'Completed', CURRENT_DATE, 2023, 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("reading_id", readingId));
        await AssertConstraintAsync(
            connectionString,
            "ck_reading_attempts_finished_year",
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, finished_year, revision, created_at, updated_at)
            VALUES (@id, @reading_id, 'Completed', '2024-01-01', 2023, 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("reading_id", readingId));
        // A reader may not remember when.
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, revision, created_at, updated_at)
            VALUES (@id, @reading_id, 'Completed', 1, NOW(), NOW());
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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task QuarterStars_KeepTheRatingsGivenInHalves()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IMigrator migrator = scope.ServiceProvider.GetRequiredService<LegivumDbContext>()
            .Database.GetService<IMigrator>();
        await migrator.MigrateAsync(MigrationBeforeQuarterStars, timeout.Token);
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO reading.ratings
                (id, account_id, work_id, half_stars, revision, created_at, updated_at)
            SELECT gen_random_uuid(), @account_id, gen_random_uuid(), halves, halves, NOW(), NOW()
            FROM generate_series(1, 10) AS halves;
            """,
            timeout.Token,
            ("account_id", Guid.CreateVersion7()));

        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        // The revision still names the halves: four stars were 8 and are 16 quarters.
        Assert.Equal(
            10,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM reading.ratings WHERE quarter_stars = revision * 2;",
                timeout.Token));

        // Going back keeps what fits and takes a quarter up to the next half.
        await ExecuteAsync(
            connectionString,
            "UPDATE reading.ratings SET quarter_stars = 13 WHERE revision = 7;",
            timeout.Token);
        await migrator.MigrateAsync(MigrationBeforeQuarterStars, timeout.Token);
        Assert.Equal(
            10,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM reading.ratings WHERE half_stars = revision;",
                timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_FromPreviousPreview_PreservesAttemptsAndProgress()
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
        Guid openAttemptId = Guid.CreateVersion7();
        Guid terminalAttemptId = Guid.CreateVersion7();
        await InsertReadingAsync(
            connectionString,
            readingId,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            timeout.Token);
        await InsertAttemptAsync(
            connectionString,
            openAttemptId,
            readingId,
            "Reading",
            null,
            timeout.Token);
        await InsertAttemptAsync(
            connectionString,
            terminalAttemptId,
            readingId,
            "Completed",
            DateOnly.FromDateTime(DateTime.UtcNow),
            timeout.Token);
        await InsertProgressAsync(
            connectionString,
            terminalAttemptId,
            1,
            "Page",
            42m,
            timeout.Token);

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            2,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM reading.attempts WHERE reading_id = @reading_id AND trashed_at IS NULL;",
                timeout.Token,
                ("reading_id", readingId)));
        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM reading.progress_observations WHERE attempt_id = @attempt_id AND value = 42;",
                timeout.Token,
                ("attempt_id", terminalAttemptId)));

        await ExecuteAsync(
            connectionString,
            "UPDATE reading.attempts SET trashed_at = NOW(), updated_at = NOW() WHERE id = @id;",
            timeout.Token,
            ("id", openAttemptId));
        await InsertAttemptAsync(
            connectionString,
            Guid.CreateVersion7(),
            readingId,
            "Paused",
            null,
            timeout.Token);
    }

    private const string ProgressInsertSql =
        """
        INSERT INTO reading.progress_observations
            (id, attempt_id, ordinal, unit, value, occurred_at, recorded_at)
        VALUES (@id, @attempt_id, @ordinal, @unit, @value, NOW(), NOW());
        """;

    private const string NoteInsertSql =
        """
        INSERT INTO reading.notes
            (id, account_id, work_id, title_snapshot, quote, text, page, search_text, revision, created_at, updated_at)
        VALUES (@id, @account_id, @work_id, 'Book', @quote::text, @text::text, @page::int, 'x', 1, NOW(), NOW());
        """;

    private const string RatingInsertSql =
        """
        INSERT INTO reading.ratings
            (id, account_id, work_id, quarter_stars, revision, created_at, updated_at)
        VALUES (@id, @account_id, @work_id, @quarter_stars, 1, NOW(), NOW());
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
        services.AddPlanningModule();
        services.AddIntakePersistence();
        services.AddSyncModule();
        services.AddMediaModule();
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
