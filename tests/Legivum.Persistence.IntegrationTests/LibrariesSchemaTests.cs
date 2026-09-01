using System.Globalization;
using System.Security.Cryptography;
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

public sealed class LibrariesSchemaTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string IdentityMigration = "20260806170731_IdentityAccess";
    private const string PreviousMigration = "20260824091834_ReadingAttemptManagement";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_OnFreshDatabase_EnforcesLibraryIdentityOwnershipAndAuditTargets()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await MigrationRunner.RunAsync(services, timeout.Token);

        string[] tables = await ReadLibraryTablesAsync(connectionString, timeout.Token);
        Assert.Equal(
            [
                "account_library_sync_states",
                "copies",
                "copy_location_history",
                "libraries",
                "library_change_journal",
                "library_invitations",
                "library_memberships",
                "locations",
            ],
            tables);
        Assert.Equal(
            4,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM pg_constraint
                WHERE conname IN
                    ('fk_libraries_accounts_created_by_account_id',
                     'fk_library_memberships_accounts_account_id',
                     'fk_library_invitations_libraries_library_id',
                     'fk_library_invitations_accounts_issuer_account_id')
                  AND contype = 'f'
                  AND confdeltype IN ('c', 'r');
                """,
                timeout.Token));

        Guid ownerAccountId = Guid.CreateVersion7();
        Guid otherAccountId = Guid.CreateVersion7();
        await InsertAccountAsync(connectionString, ownerAccountId, "OwnerAccount", timeout.Token);
        await InsertAccountAsync(connectionString, otherAccountId, "OtherAccount", timeout.Token);

        Guid libraryId = Guid.CreateVersion7();
        await InsertLibraryAsync(
            connectionString,
            libraryId,
            ownerAccountId,
            Guid.NewGuid(),
            "Philosophy",
            timeout.Token);
        await InsertMembershipAsync(
            connectionString,
            libraryId,
            ownerAccountId,
            "Owner",
            timeout.Token);
        Guid invitationId = Guid.CreateVersion7();
        Guid invitationRequestId = Guid.CreateVersion7();
        byte[] invitationHash = Enumerable.Range(0, 32)
            .Select(static value => (byte)value)
            .ToArray();
        await InsertInvitationAsync(
            connectionString,
            invitationId,
            libraryId,
            ownerAccountId,
            invitationRequestId,
            invitationHash,
            "Editor",
            timeout.Token);

        await AssertConstraintAsync(
            connectionString,
            "fk_libraries_accounts_created_by_account_id",
            """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@id, 'Missing creator', @account_id, @request_id, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("account_id", Guid.CreateVersion7()),
            ("request_id", Guid.NewGuid()));
        await AssertConstraintAsync(
            connectionString,
            "fk_library_memberships_accounts_account_id",
            """
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library_id, @account_id, 'Viewer', NOW());
            """,
            timeout.Token,
            ("library_id", libraryId),
            ("account_id", Guid.CreateVersion7()));
        await AssertConstraintAsync(
            connectionString,
            "ux_library_memberships_owner",
            """
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library_id, @account_id, 'Owner', NOW());
            """,
            timeout.Token,
            ("library_id", libraryId),
            ("account_id", otherAccountId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_memberships_role",
            """
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library_id, @account_id, 'SuperAdmin', NOW());
            """,
            timeout.Token,
            ("library_id", libraryId),
            ("account_id", otherAccountId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_memberships_sync_version",
            """
            UPDATE libraries.library_memberships
            SET sync_version = -1
            WHERE library_id = @library_id AND account_id = @account_id;
            """,
            timeout.Token,
            ("library_id", libraryId),
            ("account_id", ownerAccountId));
        await AssertConstraintAsync(
            connectionString,
            "ck_account_library_sync_states_current_version",
            """
            INSERT INTO libraries.account_library_sync_states (account_id, current_version)
            VALUES (@account_id, -1);
            """,
            timeout.Token,
            ("account_id", ownerAccountId));
        await AssertAnyConstraintAsync(
            connectionString,
            [
                "ck_library_change_journal_state",
                "ck_library_change_journal_removed_expiry",
            ],
            """
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES (@account_id, @library_id, 'Archived', 1, NOW(), NULL);
            """,
            timeout.Token,
            ("account_id", ownerAccountId),
            ("library_id", libraryId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_change_journal_version",
            """
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES (@account_id, @library_id, 'Upserted', 0, NOW(), NULL);
            """,
            timeout.Token,
            ("account_id", ownerAccountId),
            ("library_id", libraryId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_change_journal_removed_expiry",
            """
            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES (@account_id, @library_id, 'Removed', 1, NOW(), NULL);
            """,
            timeout.Token,
            ("account_id", ownerAccountId),
            ("library_id", libraryId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_invitations_role",
            """
            INSERT INTO libraries.library_invitations
                (id, library_id, issuer_account_id, role, allows_account_creation,
                 credential_hash, credential_version, creation_request_id,
                 expires_at, revision, created_at, updated_at)
            VALUES
                (@id, @library_id, @account_id, 'Owner', FALSE,
                 @credential_hash, 1, @request_id,
                 NOW() + INTERVAL '7 days', 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library_id", libraryId),
            ("account_id", ownerAccountId),
            ("credential_hash", RandomNumberGenerator.GetBytes(32)),
            ("request_id", Guid.CreateVersion7()));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_invitations_credential",
            """
            INSERT INTO libraries.library_invitations
                (id, library_id, issuer_account_id, role, allows_account_creation,
                 credential_hash, credential_version, creation_request_id,
                 expires_at, revision, created_at, updated_at)
            VALUES
                (@id, @library_id, @account_id, 'Viewer', FALSE,
                 @credential_hash, 1, @request_id,
                 NOW() + INTERVAL '7 days', 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library_id", libraryId),
            ("account_id", ownerAccountId),
            ("credential_hash", RandomNumberGenerator.GetBytes(31)),
            ("request_id", Guid.CreateVersion7()));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_invitations_lifecycle",
            """
            UPDATE libraries.library_invitations
            SET consumed_at = NOW(), revoked_at = NOW(), updated_at = NOW()
            WHERE id = @id;
            """,
            timeout.Token,
            ("id", invitationId));
        await AssertConstraintAsync(
            connectionString,
            "ck_library_invitations_lifecycle",
            """
            UPDATE libraries.library_invitations
            SET consumed_at = expires_at, updated_at = expires_at
            WHERE id = @id;
            """,
            timeout.Token,
            ("id", invitationId));
        await AssertConstraintAsync(
            connectionString,
            "ux_library_invitations_issuer_request",
            """
            INSERT INTO libraries.library_invitations
                (id, library_id, issuer_account_id, role, allows_account_creation,
                 credential_hash, credential_version, creation_request_id,
                 expires_at, revision, created_at, updated_at)
            VALUES
                (@id, @library_id, @account_id, 'Viewer', FALSE,
                 @credential_hash, 1, @request_id,
                 NOW() + INTERVAL '7 days', 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("library_id", libraryId),
            ("account_id", ownerAccountId),
            ("credential_hash", RandomNumberGenerator.GetBytes(32)),
            ("request_id", invitationRequestId));
        await AssertConstraintAsync(
            connectionString,
            "ck_security_audit_events_library_membership_target",
            """
            INSERT INTO identity.security_audit_events
                (id, event, outcome, reason, retention_class,
                 retention_policy_version, occurred_at, expires_at,
                 legal_or_incident_hold, correlation_id)
            VALUES
                (@id, 'LibraryMembershipChanged', 'Succeeded',
                 'CreatorOwnerAssigned', 'standard_account_library', 1,
                 NOW(), NOW() + INTERVAL '365 days', FALSE, md5('bad-target'));
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()));
        await AssertConstraintAsync(
            connectionString,
            "ck_security_audit_events_library_invitation_target",
            """
            INSERT INTO identity.security_audit_events
                (id, event, outcome, reason, resource_type, resource_id,
                 library_id, authorization_summary, retention_class,
                 retention_policy_version, occurred_at, expires_at,
                 legal_or_incident_hold, correlation_id)
            VALUES
                (@id, 'LibraryInvitationChanged', 'Succeeded',
                 'InvitationCreated', 'LibraryInvitation', @invitation_id,
                 @library_id, 'Owner', 'standard_account_library', 1,
                 NOW(), NOW() + INTERVAL '365 days', FALSE, md5('bad-role'));
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("invitation_id", invitationId),
            ("library_id", libraryId));
        await AssertConstraintAsync(
            connectionString,
            "ck_security_audit_events_invited_account_target",
            """
            INSERT INTO identity.security_audit_events
                (id, event, outcome, reason, resource_type, resource_id,
                 library_id, authorization_summary, retention_class,
                 retention_policy_version, occurred_at, expires_at,
                 legal_or_incident_hold, correlation_id)
            VALUES
                (@id, 'InvitedAccountCreated', 'Succeeded',
                 'InvitationAccepted', 'Library', @account_id,
                 @library_id, 'Owner', 'standard_account_library', 1,
                 NOW(), NOW() + INTERVAL '365 days', FALSE, md5('bad-invited-account'));
            """,
            timeout.Token,
            ("id", Guid.CreateVersion7()),
            ("account_id", ownerAccountId),
            ("library_id", libraryId));

        (int Successes, int UniqueViolations) race = await InsertCreationRequestRaceAsync(
            connectionString,
            ownerAccountId,
            timeout.Token);
        Assert.Equal((1, 1), race);

        string[] indexes = await ReadLibraryIndexesAsync(connectionString, timeout.Token);
        Assert.Contains("ix_library_memberships_account_cursor", indexes);
        Assert.Contains("ix_library_invitations_pending_cursor", indexes);
        Assert.Contains("ux_libraries_creator_request", indexes);
        Assert.Contains("ux_library_invitations_credential_hash", indexes);
        Assert.Contains("ux_library_invitations_issuer_request", indexes);
        Assert.Contains("ux_library_memberships_owner", indexes);
        Assert.Contains("ix_library_memberships_account_baseline_keyset", indexes);
        Assert.Contains("ix_library_change_journal_account_version", indexes);
        Assert.Contains("ix_library_change_journal_removed_expiry", indexes);
        Assert.Equal(
            2,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM information_schema.columns
                WHERE table_schema = 'libraries'
                  AND ((table_name = 'libraries' AND column_name = 'is_visible_on_profile')
                    OR (table_name = 'copies' AND column_name = 'hide_from_public'))
                  AND is_nullable = 'NO'
                  AND column_default = 'false';
                """,
                timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_FromIdentityPreview_PreservesAccountsAndAddsLibrariesSchema()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
            var migrator = context.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(IdentityMigration, timeout.Token);
        }

        Guid preservedAccountId = Guid.CreateVersion7();
        await InsertAccountAsync(
            connectionString,
            preservedAccountId,
            "PreservedAccount",
            timeout.Token);

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM identity.accounts WHERE id = @id;",
                timeout.Token,
                ("id", preservedAccountId)));
        Assert.Equal(
            8,
            (await ReadLibraryTablesAsync(connectionString, timeout.Token)).Length);
        Assert.Equal(
            4,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM information_schema.columns
                WHERE table_schema = 'identity'
                  AND table_name = 'security_audit_events'
                  AND column_name IN
                      ('resource_type', 'resource_id', 'library_id', 'authorization_summary');
                """,
                timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migration_FromPreviousVersion_PreservesLibraryDataAndAddsInvitations()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var database = CreateDatabase();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);

        await using (AsyncServiceScope scope = services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
            var migrator = context.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration, timeout.Token);
        }

        Guid accountId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        await InsertAccountAsync(connectionString, accountId, "ExistingOwner", timeout.Token);
        await InsertLibraryAsync(
            connectionString,
            libraryId,
            accountId,
            Guid.NewGuid(),
            "Existing library",
            timeout.Token);
        await InsertMembershipAsync(connectionString, libraryId, accountId, "Owner", timeout.Token);

        await MigrationRunner.RunAsync(services, timeout.Token);

        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM libraries.libraries WHERE id = @id;",
                timeout.Token,
                ("id", libraryId)));
        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE library_id = @library_id AND account_id = @account_id AND role = 'Owner';
                """,
                timeout.Token,
                ("library_id", libraryId),
                ("account_id", accountId)));
        Assert.Equal(
            1,
            await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE library_id = @library_id AND account_id = @account_id AND sync_version = 0;
                """,
                timeout.Token,
                ("library_id", libraryId),
                ("account_id", accountId)));
        Assert.Equal(
            0,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM libraries.account_library_sync_states;",
                timeout.Token));
        Assert.Contains(
            "library_invitations",
            await ReadLibraryTablesAsync(connectionString, timeout.Token));
        Assert.Contains(
            "ix_library_invitations_issuer_account_id",
            await ReadLibraryIndexesAsync(connectionString, timeout.Token));
        Assert.Equal(
            0,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM libraries.libraries WHERE id = @id AND is_visible_on_profile;",
                timeout.Token,
                ("id", libraryId)));
    }

    private static PostgreSqlContainer CreateDatabase() =>
        new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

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
        services.AddSyncModule();
        return services.BuildServiceProvider();
    }

    private static async Task InsertAccountAsync(
        string connectionString,
        Guid accountId,
        string username,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, @username, upper(@username), 'Active', FALSE,
                 @security_stamp, NOW(), NOW());
            """;
        await ExecuteAsync(
            connectionString,
            sql,
            cancellationToken,
            ("id", accountId),
            ("username", username),
            ("security_stamp", Guid.NewGuid()));
    }

    private static Task InsertLibraryAsync(
        string connectionString,
        Guid libraryId,
        Guid creatorAccountId,
        Guid creationRequestId,
        string name,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@id, @name, @account_id, @request_id, NOW(), NOW());
            """,
            cancellationToken,
            ("id", libraryId),
            ("name", name),
            ("account_id", creatorAccountId),
            ("request_id", creationRequestId));

    private static Task InsertMembershipAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        string role,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library_id, @account_id, @role, NOW());
            """,
            cancellationToken,
            ("library_id", libraryId),
            ("account_id", accountId),
            ("role", role));

    private static Task InsertInvitationAsync(
        string connectionString,
        Guid invitationId,
        Guid libraryId,
        Guid issuerAccountId,
        Guid creationRequestId,
        byte[] credentialHash,
        string role,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.library_invitations
                (id, library_id, issuer_account_id, role, allows_account_creation,
                 credential_hash, credential_version, creation_request_id,
                 expires_at, revision, created_at, updated_at)
            VALUES
                (@id, @library_id, @account_id, @role, FALSE,
                 @credential_hash, 1, @request_id,
                 NOW() + INTERVAL '7 days', 1, NOW(), NOW());
            """,
            cancellationToken,
            ("id", invitationId),
            ("library_id", libraryId),
            ("account_id", issuerAccountId),
            ("role", role),
            ("credential_hash", credentialHash),
            ("request_id", creationRequestId));

    private static async Task<(int Successes, int UniqueViolations)> InsertCreationRequestRaceAsync(
        string connectionString,
        Guid creatorAccountId,
        CancellationToken cancellationToken)
    {
        Guid requestId = Guid.NewGuid();
        Task<bool>[] attempts =
        [
            TryInsertLibraryAsync(connectionString, creatorAccountId, requestId, cancellationToken),
            TryInsertLibraryAsync(connectionString, creatorAccountId, requestId, cancellationToken),
        ];
        bool[] results = await Task.WhenAll(attempts);
        return (results.Count(result => result), results.Count(result => !result));
    }

    private static async Task<bool> TryInsertLibraryAsync(
        string connectionString,
        Guid creatorAccountId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        try
        {
            await InsertLibraryAsync(
                connectionString,
                Guid.CreateVersion7(),
                creatorAccountId,
                requestId,
                "Concurrent library",
                cancellationToken);
            return true;
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation &&
            exception.ConstraintName == "ux_libraries_creator_request")
        {
            return false;
        }
    }

    private static async Task AssertConstraintAsync(
        string connectionString,
        string constraintName,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connectionString, sql, cancellationToken, parameters));
        Assert.Equal(constraintName, exception.ConstraintName);
    }

    private static async Task AssertAnyConstraintAsync(
        string connectionString,
        string[] constraintNames,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        PostgresException exception = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connectionString, sql, cancellationToken, parameters));
        Assert.Contains(exception.ConstraintName, constraintNames);
    }

    private static async Task<string[]> ReadLibraryTablesAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        await ReadStringsAsync(
            connectionString,
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'libraries'
            ORDER BY table_name;
            """,
            cancellationToken);

    private static async Task<string[]> ReadLibraryIndexesAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        await ReadStringsAsync(
            connectionString,
            """
            SELECT indexname
            FROM pg_indexes
            WHERE schemaname = 'libraries'
            ORDER BY indexname;
            """,
            cancellationToken);

    private static async Task<string[]> ReadStringsAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }
        return [.. values];
    }

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = CreateCommand(sql, connection, parameters);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = CreateCommand(sql, connection, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlCommand CreateCommand(
        string sql,
        NpgsqlConnection connection,
        IEnumerable<(string Name, object Value)> parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return command;
    }
}
