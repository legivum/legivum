using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Features.AuditRetention;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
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
            "access_keys",
            "accounts",
            "assistant_connections",
            "instance_setup",
            "local_credentials",
            "oauth_applications",
            "oauth_authorizations",
            "oauth_scopes",
            "oauth_tokens",
            "password_resets",
            "security_audit_events",
            "token_protection_keys",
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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AuditRetentionCleanup_IsBoundedHeldIdempotentAndConcurrencySafe()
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
        await SeedAuditRetentionRowsAsync(database.GetConnectionString(), timeout.Token);

        Task<SecurityAuditCleanupResult>[] concurrent =
        [
            RunCleanupAsync(services, timeout.Token),
            RunCleanupAsync(services, timeout.Token),
        ];
        SecurityAuditCleanupResult[] firstResults = await Task.WhenAll(concurrent);
        SecurityAuditCleanupResult third = await RunCleanupAsync(services, timeout.Token);
        SecurityAuditCleanupResult idempotent = await RunCleanupAsync(services, timeout.Token);

        Assert.All(firstResults, result => Assert.InRange(result.DeletedCount, 0, 100));
        Assert.Equal(205, firstResults.Sum(result => result.DeletedCount) + third.DeletedCount);
        Assert.Equal(0, idempotent.DeletedCount);

        AuditCleanupState state = await ReadAuditCleanupStateAsync(
            database.GetConnectionString(),
            timeout.Token);
        Assert.Equal(0, state.ExpiredNotHeld);
        Assert.Equal(1, state.HeldExpired);
        Assert.Equal(1, state.Future);
        Assert.Equal(4, state.CleanupAudits);
        Assert.Equal(4, state.CriticalCleanupAudits);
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
        services.AddPlanningModule();
        services.AddIntakePersistence();
        services.AddSyncModule();
        services.AddMediaModule();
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

    private static async Task SeedAuditRetentionRowsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.security_audit_events
                (id, event, outcome, reason, occurred_at, correlation_id,
                 retention_class, retention_policy_version, expires_at,
                 legal_or_incident_hold)
            SELECT md5('expired-' || value)::uuid,
                   'LocalLogin', 'Failed', 'InvalidCredentials',
                   NOW() - INTERVAL '91 days', md5('trace-' || value),
                   'pseudonymous_abuse', 1, NOW() - INTERVAL '1 day', FALSE
            FROM generate_series(1, 205) AS value;

            INSERT INTO identity.security_audit_events
                (id, event, outcome, reason, occurred_at, correlation_id,
                 retention_class, retention_policy_version, expires_at,
                 legal_or_incident_hold)
            VALUES
                (md5('held')::uuid, 'LocalLogin', 'Failed', 'InvalidCredentials',
                 NOW() - INTERVAL '91 days', md5('held-trace'),
                 'pseudonymous_abuse', 1, NOW() - INTERVAL '1 day', TRUE),
                (md5('future')::uuid, 'LocalLogin', 'Succeeded', 'ValidCredentials',
                 NOW(), md5('future-trace'),
                 'standard_account_library', 1, NOW() + INTERVAL '365 days', FALSE);
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        Assert.Equal(207, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<SecurityAuditCleanupResult> RunCleanupAsync(
        ServiceProvider services,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await scope.ServiceProvider
            .GetRequiredService<SecurityAuditCleanupService>()
            .RunBatchAsync(cancellationToken);
    }

    private static async Task<AuditCleanupState> ReadAuditCleanupStateAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT count(*) FILTER (WHERE expires_at <= NOW() AND NOT legal_or_incident_hold),
                   count(*) FILTER (WHERE expires_at <= NOW() AND legal_or_incident_hold),
                   count(*) FILTER (WHERE event = 'LocalLogin' AND expires_at > NOW()),
                   count(*) FILTER (WHERE event = 'SecurityAuditRetentionCleanup'),
                   count(*) FILTER (
                       WHERE event = 'SecurityAuditRetentionCleanup'
                         AND retention_class = 'critical_security_admin'
                         AND retention_policy_version = 1
                         AND expires_at = occurred_at + INTERVAL '730 days'
                         AND NOT legal_or_incident_hold)
            FROM identity.security_audit_events;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return new AuditCleanupState(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4));
    }

    private sealed record AuditCleanupState(
        long ExpiredNotHeld,
        long HeldExpired,
        long Future,
        long CleanupAudits,
        long CriticalCleanupAudits);
}
