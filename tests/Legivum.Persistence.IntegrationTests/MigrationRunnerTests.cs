using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class MigrationRunnerTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const int ExpectedMigrationCount = 44;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MigrationRunner_OnFreshDatabase_CreatesHistoryAndIsIdempotent()
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromMinutes(2));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

        await database.StartAsync(timeout.Token);

        await using var provider = BuildProvider(database.GetConnectionString());
        await AssertDatabaseIsReachableAsync(provider, timeout.Token);
        Assert.False(
            await OperationsSchemaExistsAsync(
                database.GetConnectionString(),
                timeout.Token));

        await MigrationRunner.RunAsync(provider, timeout.Token);

        Assert.True(
            await OperationsSchemaExistsAsync(
                database.GetConnectionString(),
                timeout.Token));
        Assert.Equal(
            ExpectedMigrationCount,
            await MigrationHistoryCountAsync(
                database.GetConnectionString(),
                timeout.Token));

        await MigrationRunner.RunAsync(provider, timeout.Token);

        Assert.Equal(
            ExpectedMigrationCount,
            await MigrationHistoryCountAsync(
                database.GetConnectionString(),
                timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PublisherIndex_UpgradesExistingCatalogWithoutChangingRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using var provider = BuildProvider(connectionString);
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var migrator = context.Database.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync("20260909095655_NativeOAuthAuthorizationServer", timeout.Token);

        const string seed = """
            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            VALUES ('90000000-0000-0000-0000-000000000001', 'Shared', NULL,
                    '00000000-0000-0000-0000-000000000000', 'Manual', NOW(), NOW());
            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, publisher, format, created_at, updated_at)
            VALUES ('90000000-0000-0000-0000-000000000002',
                    '90000000-0000-0000-0000-000000000001', 'Shared', NULL,
                    '00000000-0000-0000-0000-000000000000', 'Manual',
                    'Existing Book', 'Existing Publisher', 'Print', NOW(), NOW());
            """;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand(seed, connection);
            await command.ExecuteNonQueryAsync(timeout.Token);
        }

        Assert.False(await PublisherIndexIsValidAsync(connectionString, timeout.Token));
        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.True(await PublisherIndexIsValidAsync(connectionString, timeout.Token));
        Assert.Equal("Existing Publisher", await ExecuteScalarAsync(
            connectionString,
            "SELECT publisher FROM catalog.editions WHERE id = '90000000-0000-0000-0000-000000000002';",
            timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadingSessionJournal_KeepsExistingTimerSessions()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using var provider = BuildProvider(connectionString);
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var migrator = context.Database.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync("20261224221543_CopyBindings", timeout.Token);

        const string seed = """
            INSERT INTO reading.sessions
                (id, account_id, reading_id, started_at, ended_at, time_zone_id,
                 utc_offset_minutes, note, source, revision, created_at, updated_at)
            VALUES ('90000000-0000-0000-0000-000000000003',
                    '90000000-0000-0000-0000-000000000004', NULL,
                    NOW() - INTERVAL '1 hour', NOW(), 'UTC', 0, 'Existing note',
                    'Web', 2, NOW() - INTERVAL '1 hour', NOW());
            """;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand(seed, connection);
            await command.ExecuteNonQueryAsync(timeout.Token);
        }

        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal("Existing note", await ExecuteScalarAsync(
            connectionString,
            "SELECT note FROM reading.sessions WHERE source = 'Web' AND revision = 2 AND trashed_at IS NULL AND times_known;",
            timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PrivateCovers_UpgradeExistingLibraryWithoutChangingBooksOrMemberships()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using var provider = BuildProvider(connectionString);
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var migrator = context.Database.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync("20260921071534_PublisherSuggestionsIndex", timeout.Token);

        const string seed = """
            INSERT INTO identity.accounts
              (id, username, normalized_username, status, is_instance_admin,
               security_stamp, created_at, updated_at)
            VALUES ('11111111-1111-7111-8111-111111111111', 'CoverUpgradeOwner',
              'COVERUPGRADEOWNER', 'Active', TRUE,
              '11111111-1111-4111-8111-111111111111', NOW(), NOW());
            INSERT INTO libraries.libraries
              (id, name, is_visible_on_profile, created_by_account_id,
               creation_request_id, created_at, updated_at)
            VALUES ('33333333-3333-7333-8333-333333333333', 'Existing Library',
              FALSE, '11111111-1111-7111-8111-111111111111',
              '33333333-3333-4333-8333-333333333333', NOW(), NOW());
            INSERT INTO libraries.library_memberships
              (library_id, account_id, role, joined_at)
            VALUES ('33333333-3333-7333-8333-333333333333',
              '11111111-1111-7111-8111-111111111111', 'Owner', NOW());
            INSERT INTO catalog.works
              (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            VALUES ('44444444-4444-7444-8444-444444444444', 'Library',
              '33333333-3333-7333-8333-333333333333',
              '33333333-3333-7333-8333-333333333333', 'Manual', NOW(), NOW());
            INSERT INTO catalog.editions
              (id, work_id, scope, owner_library_id, scope_key, provenance,
               printed_title, format, created_at, updated_at)
            VALUES ('55555555-5555-7555-8555-555555555555',
              '44444444-4444-7444-8444-444444444444', 'Library',
              '33333333-3333-7333-8333-333333333333',
              '33333333-3333-7333-8333-333333333333', 'Manual',
              'Existing Book', 'Print', NOW(), NOW());
            INSERT INTO catalog.library_editions
              (id, library_id, edition_id, edition_scope_key, edition_format,
               revision, created_at)
            VALUES ('66666666-6666-7666-8666-666666666666',
              '33333333-3333-7333-8333-333333333333',
              '55555555-5555-7555-8555-555555555555',
              '33333333-3333-7333-8333-333333333333', 'Print', 1, NOW());
            """;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand(seed, connection);
            await command.ExecuteNonQueryAsync(timeout.Token);
        }

        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        Assert.Equal(1L, await ExecuteScalarAsync(connectionString,
            "SELECT count(*) FROM libraries.library_memberships WHERE role = 'Owner';", timeout.Token));
        Assert.Equal("Existing Book", await ExecuteScalarAsync(connectionString,
            "SELECT printed_title FROM catalog.editions WHERE id = '55555555-5555-7555-8555-555555555555';", timeout.Token));
        Assert.Equal("media.book_covers", await ExecuteScalarAsync(connectionString,
            "SELECT to_regclass('media.book_covers')::text;", timeout.Token));
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Database"] =
                        connectionString,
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

    private static async Task<bool> PublisherIndexIsValidAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COALESCE((
                SELECT index_state.indisvalid
                FROM pg_index index_state
                WHERE index_state.indexrelid =
                    to_regclass('catalog.ix_editions_publisher_prefix')
            ), FALSE);
            """;
        return Assert.IsType<bool>(await ExecuteScalarAsync(connectionString, sql, cancellationToken));
    }

    private static async Task AssertDatabaseIsReachableAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<LegivumDbContext>();

        Assert.True(
            await dbContext.Database.CanConnectAsync(cancellationToken));
    }

    private static async Task<bool> OperationsSchemaExistsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.schemata
                WHERE schema_name = 'operations'
            );
            """;

        var result = await ExecuteScalarAsync(
            connectionString,
            sql,
            cancellationToken);
        return Assert.IsType<bool>(result);
    }

    private static async Task<long> MigrationHistoryCountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql =
            """SELECT COUNT(*) FROM operations."__EFMigrationsHistory";""";

        var result = await ExecuteScalarAsync(
            connectionString,
            sql,
            cancellationToken);
        return Assert.IsType<long>(result);
    }

    private static async Task<object?> ExecuteScalarAsync(
        string connectionString,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            commandText,
            connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
