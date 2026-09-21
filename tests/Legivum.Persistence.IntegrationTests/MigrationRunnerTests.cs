using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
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
    private const int ExpectedMigrationCount = 17;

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
        services.AddSyncModule();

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
