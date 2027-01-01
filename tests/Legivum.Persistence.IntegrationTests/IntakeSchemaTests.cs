using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Media;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class IntakeSchemaTests
{
    private const string AddImport =
        """
        INSERT INTO intake.imports (id, library_id, account_id, source, created_at, book_count, undone_at, kept_count)
        VALUES (gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), {0}, NOW(), {1}, {2}, {3});
        """;

    private const string AddRow =
        """
        INSERT INTO intake.import_rows
            (id, import_id, title, work_id, edition_id, catalog_entry_id, copy_id,
             category_ids, new_category_ids, reading_id, rating_id, note_ids, list_entry_id)
        SELECT gen_random_uuid(), import.id, 'A book', {0}, {1}, {1}, {1}, {2}, '{{}}', {3}, NULL, '{{}}', {4}
        FROM intake.imports import LIMIT 1;
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_KeepsOnlyImportsThatCanBeUndone()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = new PostgreSqlBuilder("postgres:18.4-alpine").Build();
        await database.StartAsync(timeout.Token);
        await using ServiceProvider services = BuildServices(database.GetConnectionString());
        await MigrationRunner.RunAsync(services, timeout.Token);
        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync(timeout.Token);

        Assert.Equal(["import_rows", "imports"], await ReadAsync(
            "SELECT tablename::text FROM pg_tables WHERE schemaname = 'intake' ORDER BY 1"));
        Assert.Equal(
            ["ix_import_rows_import_id", "ix_imports_account_library_created_desc", "pk_import_rows", "pk_imports"],
            await ReadAsync("SELECT indexname::text FROM pg_indexes WHERE schemaname = 'intake' ORDER BY 1"));
        // What was added belongs to other modules, so only the rows are tied.
        Assert.Equal(["fk_import_rows_imports_import_id"], await ReadAsync(
            """
            SELECT conname::text FROM pg_constraint
            WHERE contype = 'f' AND connamespace = 'intake'::regnamespace
            """));

        await ExecuteAsync(AddImport, "'goodreads'", "2", "NULL", "NULL");
        await RefuseAsync("ck_imports_source", AddImport, "'Goodreads'", "2", "NULL", "NULL");
        await RefuseAsync("ck_imports_book_count", AddImport, "'goodreads'", "0", "NULL", "NULL");
        await RefuseAsync("ck_imports_undone", AddImport, "'goodreads'", "2", "NOW()", "NULL");
        await RefuseAsync("ck_imports_undone", AddImport, "'goodreads'", "2", "NOW()", "3");

        const string id = "gen_random_uuid()";
        await ExecuteAsync(AddRow, id, id, $"ARRAY[{id}]", id, "NULL");
        await ExecuteAsync(AddRow, "NULL", "NULL", "'{}'", "NULL", id);
        await RefuseAsync("ck_import_rows_adds", AddRow, id, "NULL", "'{}'", "NULL", "NULL");
        await RefuseAsync("ck_import_rows_book", AddRow, "NULL", id, "'{}'", "NULL", "NULL");
        await RefuseAsync("ck_import_rows_book", AddRow, id, "NULL", $"ARRAY[{id}]", id, "NULL");
        await RefuseAsync("ck_import_rows_reading", AddRow, "NULL", "NULL", "'{}'", id, "NULL");

        await ExecuteAsync("DELETE FROM intake.imports");
        Assert.Equal(["0"], await ReadAsync("SELECT count(*)::text FROM intake.import_rows"));

        async Task<string[]> ReadAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(timeout.Token);
            var lines = new List<string>();
            while (await reader.ReadAsync(timeout.Token))
            {
                lines.Add(reader.GetString(0));
            }
            return [.. lines];
        }

        async Task ExecuteAsync(string sql, params object[] values)
        {
            await using var command = new NpgsqlCommand(
                values.Length == 0
                    ? sql
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, sql, values),
                connection);
            await command.ExecuteNonQueryAsync(timeout.Token);
        }

        async Task RefuseAsync(string constraint, string sql, params object[] values)
        {
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(sql, values));
            Assert.Equal(constraint, refused.ConstraintName);
        }
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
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
}
