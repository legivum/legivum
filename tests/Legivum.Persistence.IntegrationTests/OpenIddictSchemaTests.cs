using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

// The OAuth token lifecycle lives in the single Legivum migration chain under
// IdentityAccess ownership. There is no parallel Legivum-authored authorization
// code or refresh token table.
public sealed class OpenIddictSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FreshMigration_PlacesTheOAuthTablesUnderIdentityAccessOwnership()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = await StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();

        await using ServiceProvider provider = BuildProvider(connectionString);
        await MigrateAsync(provider, targetMigration: null, timeout.Token);

        string[] tables = await ReadTablesAsync(connectionString, "identity", timeout.Token);
        Assert.Contains("oauth_applications", tables);
        Assert.Contains("oauth_authorizations", tables);
        Assert.Contains("oauth_scopes", tables);
        Assert.Contains("oauth_tokens", tables);

        // Every OAuth table belongs to the IdentityAccess schema; nothing was
        // scattered into the default public schema.
        string[] publicTables = await ReadTablesAsync(connectionString, "public", timeout.Token);
        Assert.DoesNotContain(publicTables, table => table.StartsWith("OpenIddict", StringComparison.Ordinal));
        Assert.DoesNotContain(publicTables, table => table.StartsWith("oauth_", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UpgradeFromPreviousRelease_AddsTheOAuthTablesWithoutRebuildingTheDatabase()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = await StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();

        await using ServiceProvider provider = BuildProvider(connectionString);
        const string previousRelease = "20260829080817_SyncOperationReceipts";
        const string currentRelease = "20260909095655_NativeOAuthAuthorizationServer";
        IReadOnlyList<string> migrations = ReadMigrations(provider);
        Assert.Contains(previousRelease, migrations);
        Assert.Contains(currentRelease, migrations);

        // Bring the database to the previously shipped migration, populate it,
        // and then upgrade in place.
        await MigrateAsync(provider, previousRelease, timeout.Token);
        string[] beforeUpgrade = await ReadTablesAsync(connectionString, "identity", timeout.Token);
        Assert.DoesNotContain("oauth_tokens", beforeUpgrade);
        Assert.Contains("accounts", beforeUpgrade);

        Guid accountId = await SeedAccountAsync(connectionString, timeout.Token);

        await MigrateAsync(provider, currentRelease, timeout.Token);

        string[] afterUpgrade = await ReadTablesAsync(connectionString, "identity", timeout.Token);
        Assert.Contains("oauth_tokens", afterUpgrade);
        Assert.Contains("oauth_applications", afterUpgrade);
        Assert.Equal(currentRelease, await ReadLastAppliedMigrationAsync(connectionString, timeout.Token));

        // Pre-existing data survived the upgrade untouched.
        Assert.Equal(accountId, await ReadSeededAccountAsync(connectionString, timeout.Token));
    }

    private static async Task<PostgreSqlContainer> StartAsync(CancellationToken cancellationToken)
    {
        var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(cancellationToken);
        return database;
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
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

    private static IReadOnlyList<string> ReadMigrations(IServiceProvider services)
    {
        using IServiceScope scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        return [.. context.Database.GetMigrations()];
    }

    private static async Task MigrateAsync(
        IServiceProvider services,
        string? targetMigration,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        IMigrator migrator = context.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync(targetMigration, cancellationToken);
    }

    private static async Task<string[]> ReadTablesAsync(
        string connectionString,
        string schema,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = @schema;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("schema", schema);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var tables = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(reader.GetString(0));
        }
        return [.. tables];
    }

    private static async Task<string> ReadLastAppliedMigrationAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql =
            """SELECT "MigrationId" FROM operations."__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;""";
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<Guid> SeedAccountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        Guid accountId = Guid.CreateVersion7();
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES (@id, 'UpgradeProbe', 'upgradeprobe', 'Active', false,
                    @securityStamp, NOW(), NOW());
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", accountId);
        command.Parameters.AddWithValue("securityStamp", Guid.CreateVersion7());
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
        return accountId;
    }

    private static async Task<Guid> ReadSeededAccountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql =
            "SELECT id FROM identity.accounts WHERE normalized_username = 'upgradeprobe';";
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(cancellationToken));
    }
}
