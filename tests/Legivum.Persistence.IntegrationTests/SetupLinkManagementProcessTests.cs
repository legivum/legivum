using System.Diagnostics;
using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class SetupLinkManagementProcessTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string SetupOrigin = "http://localhost:8080";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SetupLink_AcrossRotationAndCompletion_IsOneTimeHashedAndRedacted()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword($"secret-{Guid.NewGuid():N}")
            .Build();

        await database.StartAsync(timeout.Token);
        await using ServiceProvider services = BuildServices(database.GetConnectionString());
        await MigrationRunner.RunAsync(services, timeout.Token);

        DateTimeOffset firstStartedAt = DateTimeOffset.UtcNow;
        ProcessResult first = await RunManagementAsync(
            database.GetConnectionString(),
            SetupOrigin,
            timeout.Token);
        DateTimeOffset firstCompletedAt = DateTimeOffset.UtcNow;
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(string.Empty, first.StandardError);
        string firstToken = AssertSetupUrl(first.StandardOutput, SetupOrigin);
        SetupCredentialState firstState = await ReadSetupCredentialAsync(
            database.GetConnectionString(),
            timeout.Token);
        Assert.Equal(1, firstState.Generation);
        Assert.Equal((short)1, firstState.Version);
        byte[] firstSecret = WebEncoders.Base64UrlDecode(firstToken);
        Assert.Equal(SHA256.HashData(firstSecret), firstState.Hash);
        Assert.False(firstSecret.AsSpan().SequenceEqual(firstState.Hash));
        Assert.InRange(
            firstState.ExpiresAt,
            firstStartedAt.AddMinutes(14).AddSeconds(50),
            firstCompletedAt.AddMinutes(15).AddSeconds(10));

        ProcessResult second = await RunManagementAsync(
            database.GetConnectionString(),
            "https://library.example",
            timeout.Token);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(string.Empty, second.StandardError);
        string secondToken = AssertSetupUrl(second.StandardOutput, "https://library.example");
        SetupCredentialState secondState = await ReadSetupCredentialAsync(
            database.GetConnectionString(),
            timeout.Token);
        Assert.NotEqual(firstToken, secondToken);
        Assert.Equal(2, secondState.Generation);
        byte[] secondSecret = WebEncoders.Base64UrlDecode(secondToken);
        Assert.Equal(SHA256.HashData(secondSecret), secondState.Hash);
        Assert.False(secondSecret.AsSpan().SequenceEqual(secondState.Hash));
        Assert.NotEqual(firstState.Hash, secondState.Hash);
        string[] auditEvents = await ReadSetupLinkAuditEventsAsync(
            database.GetConnectionString(),
            timeout.Token);
        Assert.Equal(
        [
            "InstanceSetupLinkIssued:Succeeded:Created",
            "InstanceSetupLinkIssued:Succeeded:Rotated",
        ],
            auditEvents);
        Assert.All(auditEvents, auditEvent =>
        {
            Assert.DoesNotContain(firstToken, auditEvent, StringComparison.Ordinal);
            Assert.DoesNotContain(secondToken, auditEvent, StringComparison.Ordinal);
        });

        Guid administratorId = await CreateAdministratorAsync(
            database.GetConnectionString(),
            timeout.Token);
        ProcessResult administratorExists = await RunManagementAsync(
            database.GetConnectionString(),
            SetupOrigin,
            timeout.Token);
        Assert.NotEqual(0, administratorExists.ExitCode);
        Assert.Equal(string.Empty, administratorExists.StandardOutput);
        Assert.Equal("Instance setup is already complete.\n", administratorExists.StandardError);
        Assert.Equal(
            2,
            (await ReadSetupCredentialAsync(database.GetConnectionString(), timeout.Token)).Generation);

        await CompleteSetupAsync(
            database.GetConnectionString(),
            administratorId,
            timeout.Token);
        ProcessResult completed = await RunManagementAsync(
            database.GetConnectionString(),
            SetupOrigin,
            timeout.Token);
        Assert.NotEqual(0, completed.ExitCode);
        Assert.Equal(string.Empty, completed.StandardOutput);
        Assert.Equal("Instance setup is already complete.\n", completed.StandardError);

        string disclosure = string.Concat(
            first.StandardOutput,
            first.StandardError,
            second.StandardError,
            administratorExists.StandardError,
            completed.StandardOutput,
            completed.StandardError);
        Assert.DoesNotContain(database.GetConnectionString(), disclosure, StringComparison.Ordinal);
        Assert.DoesNotContain(firstToken, second.StandardOutput, StringComparison.Ordinal);
        Assert.DoesNotContain(secondToken, completed.StandardError, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("http://192.168.1.20")]
    [InlineData("https://library.example/subpath")]
    [InlineData("https://user:password@library.example")]
    [InlineData("https://library.example?source=setup")]
    [InlineData("https://library.example:0")]
    [InlineData(" https://library.example")]
    public async Task SetupLink_WithInvalidOrigin_FailsBeforeDatabaseAccessWithoutDisclosure(
        string origin)
    {
        const string connectionCanary =
            "Host=127.0.0.1;Port=1;Database=legivum;Password=origin-secret-canary";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        ProcessResult result = await RunManagementAsync(
            connectionCanary,
            origin,
            timeout.Token);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(string.Empty, result.StandardOutput);
        Assert.Equal("The setup link could not be created.\n", result.StandardError);
        Assert.DoesNotContain(connectionCanary, result.StandardError, StringComparison.Ordinal);
        Assert.DoesNotContain(origin, result.StandardError, StringComparison.Ordinal);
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

    private static async Task<ProcessResult> RunManagementAsync(
        string connectionString,
        string origin,
        CancellationToken cancellationToken)
    {
        string assemblyPath = Path.Combine(
            AppContext.BaseDirectory,
            "Legivum.Management.dll");
        Assert.True(File.Exists(assemblyPath), $"Management artifact missing: {assemblyPath}");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(assemblyPath);
        startInfo.ArgumentList.Add("setup-link");
        startInfo.Environment.Remove("ConnectionStrings__Database_FILE");
        startInfo.Environment["ConnectionStrings__Database"] = connectionString;
        startInfo.Environment["LEGIVUM_ORIGIN"] = origin;

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Management process did not start.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new ProcessResult(
            process.ExitCode,
            await standardOutput,
            await standardError);
    }

    private static string AssertSetupUrl(string output, string expectedOrigin)
    {
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string line = Assert.Single(lines);
        var uri = new Uri(line);
        var origin = new Uri(expectedOrigin);
        Assert.Equal(origin.Scheme, uri.Scheme);
        Assert.Equal(origin.Host, uri.Host);
        Assert.Equal(origin.Port, uri.Port);
        Assert.Equal("/setup", uri.AbsolutePath);
        Assert.Equal(string.Empty, uri.Query);
        Assert.StartsWith("#token=v1.", uri.Fragment, StringComparison.Ordinal);
        string token = uri.Fragment["#token=v1.".Length..];
        Assert.Equal(32, WebEncoders.Base64UrlDecode(token).Length);
        return token;
    }

    private static async Task<SetupCredentialState> ReadSetupCredentialAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT credential_hash, credential_version, credential_expires_at, generation
            FROM identity.instance_setup
            WHERE id = 1;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return new SetupCredentialState(
            reader.GetFieldValue<byte[]>(0),
            reader.GetInt16(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            reader.GetInt64(3));
    }

    private static async Task<string[]> ReadSetupLinkAuditEventsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT event || ':' || outcome || ':' || reason
            FROM identity.security_audit_events
            WHERE event = 'InstanceSetupLinkIssued'
            ORDER BY occurred_at, id;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(reader.GetString(0));
        }
        return [.. events];
    }

    private static async Task<Guid> CreateAdministratorAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, 'Admin', 'ADMIN', 'Active', TRUE,
                 @security_stamp, @now, @now);
            """;
        Guid accountId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", accountId);
        command.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
        command.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
        return accountId;
    }

    private static async Task CompleteSetupAsync(
        string connectionString,
        Guid administratorId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE identity.instance_setup
            SET status = 'Completed',
                credential_hash = NULL,
                credential_version = NULL,
                credential_expires_at = NULL,
                completed_at = @now,
                completed_by_account_id = @account_id
            WHERE instance_setup.id = 1;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("account_id", administratorId);
        command.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private sealed record ProcessResult(
        int ExitCode,
        string StandardOutput,
        string StandardError);

    private sealed record SetupCredentialState(
        byte[] Hash,
        short Version,
        DateTimeOffset ExpiresAt,
        long Generation);
}
