using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.IdentityAccess;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class IdentityAccessSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_OnFreshDatabase_CreatesIdentitySchemaAndEnforcesNormalizedUsernameUniqueness()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

        await database.StartAsync(timeout.Token);
        await using ServiceProvider services = BuildServices(database.GetConnectionString());
        await MigrationRunner.RunAsync(services, timeout.Token);

        string[] tables = await ReadTableNamesAsync(database.GetConnectionString(), timeout.Token);
        Assert.Equal(
        [
            "accounts",
            "instance_setup",
            "local_credentials",
            "security_audit_events",
            "web_sessions",
        ],
            tables);

        (short Id, string Status, long Generation) setup =
            await ReadSetupStateAsync(database.GetConnectionString(), timeout.Token);
        Assert.Equal((short)1, setup.Id);
        Assert.Equal("Pending", setup.Status);
        Assert.Equal(0, setup.Generation);

        (int Successes, int UniqueViolations) race = await InsertUsernameRaceAsync(
            database.GetConnectionString(),
            timeout.Token);
        Assert.Equal(1, race.Successes);
        Assert.Equal(1, race.UniqueViolations);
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
        return services.BuildServiceProvider();
    }

    private static async Task<string[]> ReadTableNamesAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'identity'
            ORDER BY table_name;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var names = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }
        return [.. names];
    }

    private static async Task<(short Id, string Status, long Generation)> ReadSetupStateAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, status, generation
            FROM identity.instance_setup;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var result = (reader.GetInt16(0), reader.GetString(1), reader.GetInt64(2));
        Assert.False(await reader.ReadAsync(cancellationToken));
        return result;
    }

    private static async Task<(int Successes, int UniqueViolations)> InsertUsernameRaceAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        Task<bool>[] attempts =
        [
            InsertAccountAsync(connectionString, "Arda", cancellationToken),
            InsertAccountAsync(connectionString, "arda", cancellationToken),
        ];
        bool[] results = await Task.WhenAll(attempts);
        return (results.Count(result => result), results.Count(result => !result));
    }

    private static async Task<bool> InsertAccountAsync(
        string connectionString,
        string username,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, @username, 'ARDA', 'Active', TRUE,
                 @security_stamp, @now, @now);
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("username", username);
        command.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
        command.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }
}
