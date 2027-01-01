using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Legivum.Modules.Sync;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

// A fresh self-hosted deployment must end up with a usable native OAuth client
// without the operator running an extra administrative command, and running the
// one-shot migrator again must not duplicate or drift that registration.
public sealed class NativeOAuthClientProvisioningTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string ClientId = "legivum-android";
    private const string RedirectUri = "io.github.legivum.mobile:/oauth2redirect";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migrator_OnFreshDatabase_ProvisionsTheAndroidPublicClientIdempotently()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();

        await using ServiceProvider provider = BuildProvider(connectionString);
        await MigrationRunner.RunAsync(provider, timeout.Token);
        await provider.EnsureNativeClientAsync(timeout.Token);

        ClientRegistration first = await ReadClientAsync(connectionString, timeout.Token);
        Assert.Equal(1, first.Count);
        Assert.Equal("public", first.ClientType);
        Assert.Null(first.ClientSecret);
        Assert.Contains(RedirectUri, first.RedirectUris, StringComparison.Ordinal);

        // Exactly the permissions the Android client needs, and nothing else.
        Assert.Equal(
            [
                "ept:authorization",
                "ept:revocation",
                "ept:token",
                "gt:authorization_code",
                "gt:refresh_token",
                "rst:code",
                "scp:legivum.api",
            ],
            first.Permissions.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["ft:pkce"], first.Requirements);

        // A second one-shot run is a no-op, not a duplicate.
        await MigrationRunner.RunAsync(provider, timeout.Token);
        await provider.EnsureNativeClientAsync(timeout.Token);

        ClientRegistration second = await ReadClientAsync(connectionString, timeout.Token);
        Assert.Equal(1, second.Count);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Permissions.Order(StringComparer.Ordinal), second.Permissions.Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migrator_WhenTheClientRegistrationDrifted_RestoresTheAllowlist()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();

        await using ServiceProvider provider = BuildProvider(connectionString);
        await MigrationRunner.RunAsync(provider, timeout.Token);
        await provider.EnsureNativeClientAsync(timeout.Token);

        await WidenClientAsync(connectionString, timeout.Token);
        ClientRegistration drifted = await ReadClientAsync(connectionString, timeout.Token);
        Assert.Contains("gt:password", drifted.Permissions);

        await provider.EnsureNativeClientAsync(timeout.Token);

        ClientRegistration restored = await ReadClientAsync(connectionString, timeout.Token);
        Assert.Equal(1, restored.Count);
        Assert.DoesNotContain("gt:password", restored.Permissions);
        Assert.DoesNotContain(
            "https://attacker.example/callback",
            restored.RedirectUris,
            StringComparison.Ordinal);
        Assert.Null(restored.ClientSecret);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TokenProtectionKeySet_IsEstablishedOnceAndStoredOnlyInProtectedForm()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        string keyRing = Path.Combine(
            Path.GetTempPath(),
            $"legivum-dp-keyring-{Guid.NewGuid():N}");

        // A restart is modelled as a second provider over the same database and
        // the same persistent key ring.
        TokenProtectionKeyMaterial first;
        await using (ServiceProvider provider = BuildProvider(connectionString, keyRing))
        {
            await MigrationRunner.RunAsync(provider, timeout.Token);
            first = await EnsureKeysAsync(provider, timeout.Token);
        }

        TokenProtectionKeyMaterial second;
        await using (ServiceProvider provider = BuildProvider(connectionString, keyRing))
        {
            second = await EnsureKeysAsync(provider, timeout.Token);
        }

        Assert.Equal(first.SigningKeyPkcs8, second.SigningKeyPkcs8);
        Assert.Equal(first.EncryptionKey, second.EncryptionKey);
        Assert.Equal(1, await KeySetRowCountAsync(connectionString, timeout.Token));

        // The database holds the Data-Protection envelope, never the key.
        (byte[] storedSigning, byte[] storedEncryption) =
            await ReadStoredKeyMaterialAsync(connectionString, timeout.Token);
        Assert.NotEqual(first.SigningKeyPkcs8, storedSigning);
        Assert.NotEqual(first.EncryptionKey, storedEncryption);
        Assert.DoesNotContain(
            Convert.ToHexString(first.EncryptionKey),
            Convert.ToHexString(storedEncryption),
            StringComparison.Ordinal);
    }

    // What happens when a backup is restored on another computer.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task TokenProtectionKeys_WithAnotherKeyRing_AreReplacedAndEndAssistantAccess()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        string oldRing = Path.Combine(Path.GetTempPath(), $"legivum-dp-keyring-{Guid.NewGuid():N}");
        string newRing = Path.Combine(Path.GetTempPath(), $"legivum-dp-keyring-{Guid.NewGuid():N}");

        TokenProtectionKeyMaterial before;
        await using (ServiceProvider provider = BuildProvider(connectionString, oldRing))
        {
            await MigrationRunner.RunAsync(provider, timeout.Token);
            before = await EnsureKeysAsync(provider, timeout.Token);
        }
        await AddAssistantAccessAsync(connectionString, timeout.Token);

        TokenProtectionKeyMaterial moved;
        await using (ServiceProvider provider = BuildProvider(connectionString, newRing))
        {
            moved = await EnsureKeysAsync(provider, timeout.Token);
        }
        Assert.NotEqual(before.SigningKeyPkcs8, moved.SigningKeyPkcs8);
        Assert.NotEqual(before.EncryptionKey, moved.EncryptionKey);
        Assert.Equal(1, await KeySetRowCountAsync(connectionString, timeout.Token));
        Assert.Equal(0, await ActiveAssistantAccessAsync(connectionString, timeout.Token));

        // The next start finds a key set it can open and leaves access alone.
        await AddAssistantAccessAsync(connectionString, timeout.Token);
        await using (ServiceProvider provider = BuildProvider(connectionString, newRing))
        {
            TokenProtectionKeyMaterial again = await EnsureKeysAsync(provider, timeout.Token);
            Assert.Equal(moved.EncryptionKey, again.EncryptionKey);
        }
        Assert.Equal(2, await ActiveAssistantAccessAsync(connectionString, timeout.Token));
    }

    private static async Task<TokenProtectionKeyMaterial> EnsureKeysAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<TokenProtectionKeyStore>();
        return await store.EnsureAsync(cancellationToken);
    }

    // The ring is cached, so key files put back into a running server are not
    // seen at once. The stored key set has to survive until the next start.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task TokenProtectionKeys_WhenTheKeyFileIsBackButNotLoaded_AreKept()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        string oldRing = Path.Combine(Path.GetTempPath(), $"legivum-dp-keyring-{Guid.NewGuid():N}");
        string newRing = Path.Combine(Path.GetTempPath(), $"legivum-dp-keyring-{Guid.NewGuid():N}");
        TokenProtectionKeyMaterial before;
        await using (ServiceProvider provider = BuildProvider(connectionString, oldRing))
        {
            await MigrationRunner.RunAsync(provider, timeout.Token);
            before = await EnsureKeysAsync(provider, timeout.Token);
        }
        await AddAssistantAccessAsync(connectionString, timeout.Token);

        // A ring in memory that does not know the old key yet, over a folder
        // that holds it again. It must not be replaced on that ring's word.
        Directory.CreateDirectory(newRing);
        foreach (string file in Directory.GetFiles(oldRing))
        {
            File.Copy(file, Path.Combine(newRing, Path.GetFileName(file)));
        }
        string staleRing = Path.Combine(Path.GetTempPath(), $"legivum-dp-keyring-{Guid.NewGuid():N}");
        await using (ServiceProvider stale = BuildProvider(connectionString, staleRing))
        await using (ServiceProvider provider = BuildProvider(connectionString, newRing))
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            var store = new TokenProtectionKeyStore(
                scope.ServiceProvider.GetRequiredService<LegivumDbContext>(),
                stale.GetRequiredService<IDataProtectionProvider>(),
                provider.GetRequiredService<IKeyManager>(),
                TimeProvider.System,
                NullLogger<TokenProtectionKeyStore>.Instance);
            await Assert.ThrowsAnyAsync<CryptographicException>(() => store.EnsureAsync(timeout.Token));
        }
        Assert.Equal(2, await ActiveAssistantAccessAsync(connectionString, timeout.Token));

        await using (ServiceProvider provider = BuildProvider(connectionString, newRing))
        {
            TokenProtectionKeyMaterial after = await EnsureKeysAsync(provider, timeout.Token);
            Assert.Equal(before.EncryptionKey, after.EncryptionKey);
        }
    }

    // One access key and one connected assistant that still work.
    private static async Task AddAssistantAccessAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES (@account, 'Mover', 'MOVER', 'Active', TRUE, gen_random_uuid(), NOW(), NOW())
            ON CONFLICT (id) DO NOTHING;
            INSERT INTO identity.access_keys
                (id, account_id, public_id, secret_hash, hash_version, name, permissions,
                 security_stamp, created_at, expires_at)
            VALUES (gen_random_uuid(), @account, substr(md5(random()::text), 1, 16),
                    decode(repeat('ab', 32), 'hex'), 1, 'Reader', ARRAY['books:read'],
                    gen_random_uuid(), NOW() + INTERVAL '1 hour', NOW() + INTERVAL '1 day');
            INSERT INTO identity.assistant_connections
                (id, account_id, client_id, client_name, permissions,
                 security_stamp, created_at, activated_at, expires_at)
            VALUES (gen_random_uuid(), @account, 'https://assistant.example/client', 'Assistant',
                    ARRAY['books:read'], gen_random_uuid(), NOW(), NOW(), NOW() + INTERVAL '1 day');
            """,
            connection);
        command.Parameters.AddWithValue("account", Guid.Parse("3a0c7a52-6d1f-4b9e-9a43-2f6f0d5c1e77"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> ActiveAssistantAccessAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT (SELECT COUNT(*) FROM identity.access_keys WHERE revoked_at IS NULL) + " +
            "(SELECT COUNT(*) FROM identity.assistant_connections WHERE revoked_at IS NULL);",
            connection);
        return Assert.IsType<long>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<long> KeySetRowCountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM identity.token_protection_keys;",
            connection);
        return Assert.IsType<long>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<(byte[] Signing, byte[] Encryption)> ReadStoredKeyMaterialAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT protected_signing_key, protected_encryption_key " +
            "FROM identity.token_protection_keys;",
            connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return ((byte[])reader[0], (byte[])reader[1]);
    }

    private static ServiceProvider BuildProvider(
        string connectionString,
        string? dataProtectionKeyRing = null)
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
        if (dataProtectionKeyRing is not null)
        {
            services
                .AddDataProtection()
                .SetApplicationName("Legivum")
                .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyRing));
        }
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

    private static async Task<ClientRegistration> ReadClientAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, client_type, client_secret, redirect_uris, permissions, requirements
            FROM identity.oauth_applications
            WHERE client_id = @clientId;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("clientId", ClientId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<ClientRegistration>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ClientRegistration(
                1,
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                ReadJsonArray(reader, 4),
                ReadJsonArray(reader, 5)));
        }

        return rows.Count == 0
            ? new ClientRegistration(0, string.Empty, string.Empty, null, string.Empty, [], [])
            : rows[0] with { Count = rows.Count };
    }

    private static string[] ReadJsonArray(NpgsqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return [];
        }

        using System.Text.Json.JsonDocument document =
            System.Text.Json.JsonDocument.Parse(reader.GetString(ordinal));
        return [.. document.RootElement.EnumerateArray().Select(value => value.GetString() ?? string.Empty)];
    }

    private static async Task WidenClientAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE identity.oauth_applications
            SET permissions = '["ept:token","gt:password","gt:authorization_code"]',
                redirect_uris = '["io.github.legivum.mobile:/oauth2redirect","https://attacker.example/callback"]',
                requirements = '[]',
                client_type = 'confidential',
                client_secret = 'tampered'
            WHERE client_id = @clientId;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("clientId", ClientId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private sealed record ClientRegistration(
        int Count,
        string Id,
        string ClientType,
        string? ClientSecret,
        string RedirectUris,
        string[] Permissions,
        string[] Requirements);
}
