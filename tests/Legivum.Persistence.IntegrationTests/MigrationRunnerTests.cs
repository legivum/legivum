using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class MigrationRunnerTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const int ExpectedMigrationCount = 16;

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

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Database"] =
                        database.GetConnectionString(),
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

        await using var provider = services.BuildServiceProvider();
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
