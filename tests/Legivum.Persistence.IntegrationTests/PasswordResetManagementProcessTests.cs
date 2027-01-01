using System.Diagnostics;
using System.Security.Cryptography;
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
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class PasswordResetManagementProcessTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string Origin = "http://localhost:8080";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ResetLink_ListsAccountsAndStoresOnlyTheCredentialHash()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword($"secret-{Guid.NewGuid():N}")
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using (ServiceProvider services = BuildServices(connectionString))
        {
            await MigrationRunner.RunAsync(services, timeout.Token);
        }
        Guid accountId = await CreateAccountAsync(connectionString, timeout.Token);

        ProcessResult usage = await RunAsync(connectionString, ["reset-link"], timeout.Token);
        Assert.Equal(64, usage.ExitCode);
        Assert.Equal(string.Empty, usage.StandardOutput);

        ProcessResult listed = await RunAsync(connectionString, ["list-accounts"], timeout.Token);
        Assert.Equal(0, listed.ExitCode);
        string listing = Assert.Single(listed.StandardOutput.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith("Admin\tadministrator\tactive\tcreated ", listing, StringComparison.Ordinal);

        // A member-chosen name cannot drive the operator's terminal or forge rows.
        await CreateAccountAsync(
            connectionString,
            "Mallory\u001b]52;c;cHduZWQ=\u0007\nAdmin\tadministrator\u202e",
            "MALLORY-ESCAPE",
            timeout.Token);
        ProcessResult escaped = await RunAsync(connectionString, ["list-accounts"], timeout.Token);
        string[] rows = escaped.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        string mallory = Assert.Single(rows, row => row.StartsWith("Mallory", StringComparison.Ordinal));
        Assert.StartsWith(
            "Mallory\\u{001B}]52;c;cHduZWQ=\\u{0007}\\u{000A}Admin\\u{0009}administrator\\u{202E}\tmember\t",
            mallory,
            StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', escaped.StandardOutput);

        ProcessResult unknown = await RunAsync(
            connectionString,
            ["reset-link", "Nobody"],
            timeout.Token);
        Assert.Equal(1, unknown.ExitCode);
        Assert.Equal(string.Empty, unknown.StandardOutput);
        Assert.Equal("No active account has this username.\n", unknown.StandardError);

        ProcessResult issued = await RunAsync(
            connectionString,
            ["reset-link", "admin"],
            timeout.Token);
        Assert.Equal(0, issued.ExitCode);
        Assert.StartsWith("Single-use link for Admin; expires ", issued.StandardError, StringComparison.Ordinal);
        var link = new Uri(Assert.Single(issued.StandardOutput.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries)));
        Assert.Equal("/reset-password", link.AbsolutePath);
        Assert.Equal(string.Empty, link.Query);
        Assert.StartsWith("#token=v1.", link.Fragment, StringComparison.Ordinal);
        string token = link.Fragment["#token=v1.".Length..];
        byte[] secret = WebEncoders.Base64UrlDecode(token);
        Assert.Equal(32, secret.Length);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(timeout.Token);
        await using (var command = new NpgsqlCommand(
            "SELECT account_id, credential_hash FROM identity.password_resets;",
            connection))
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(timeout.Token))
        {
            Assert.True(await reader.ReadAsync(timeout.Token));
            Assert.Equal(accountId, reader.GetGuid(0));
            Assert.Equal(SHA256.HashData(secret), (byte[])reader[1]);
            Assert.False(await reader.ReadAsync(timeout.Token));
        }
        await using (var audit = new NpgsqlCommand(
            "SELECT row_to_json(e)::text FROM identity.security_audit_events e " +
            "WHERE event = 'PasswordResetLinkIssued';",
            connection))
        {
            string auditEvent = Assert.IsType<string>(
                await audit.ExecuteScalarAsync(timeout.Token));
            Assert.DoesNotContain(token, auditEvent, StringComparison.Ordinal);
        }
        Assert.DoesNotContain(token, issued.StandardError, StringComparison.Ordinal);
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

    private static Task<Guid> CreateAccountAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        CreateAccountAsync(connectionString, "Admin", "ADMIN", cancellationToken, isAdmin: true);

    private static async Task<Guid> CreateAccountAsync(
        string connectionString,
        string username,
        string normalizedUsername,
        CancellationToken cancellationToken,
        bool isAdmin = false)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, @username, @normalized_username, 'Active', @is_admin,
                 @security_stamp, @now, @now);
            """;
        Guid accountId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", accountId);
        command.Parameters.AddWithValue("username", username);
        command.Parameters.AddWithValue("normalized_username", normalizedUsername);
        command.Parameters.AddWithValue("is_admin", isAdmin);
        command.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
        command.Parameters.AddWithValue("now", DateTimeOffset.UtcNow);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
        return accountId;
    }

    private static async Task<ProcessResult> RunAsync(
        string connectionString,
        string[] arguments,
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
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.Environment.Remove("ConnectionStrings__Database_FILE");
        startInfo.Environment["ConnectionStrings__Database"] = connectionString;
        startInfo.Environment["LEGIVUM_ORIGIN"] = Origin;

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Management process did not start.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
