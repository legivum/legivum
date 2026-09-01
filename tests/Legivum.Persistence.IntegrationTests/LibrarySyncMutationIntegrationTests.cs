using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Members;
using Legivum.Modules.Libraries.Features.Sync;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibrarySyncMutationIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WriterWithoutAmbientTransaction_FailsBeforeMutatingState()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        await InsertAccountAsync(
            connectionString,
            accountId,
            "NoTransactionAccount",
            isInstanceAdmin: false,
            timeout.Token);
        await InsertLibraryAsync(connectionString, libraryId, accountId, timeout.Token);

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var writer = new LibrarySyncMutationWriter(context);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => writer.CreateOwnerAsync(
                libraryId,
                accountId,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                timeout.Token));

        Assert.Equal(
            "Library membership sync mutations require an ambient database transaction.",
            exception.Message);
        Assert.False(context.ChangeTracker.HasChanges());
        Assert.Equal(0, await CountAsync(
            connectionString,
            "SELECT count(*) FROM libraries.account_library_sync_states WHERE account_id = @account_id;",
            timeout.Token,
            ("account_id", accountId)));
        Assert.Equal(0, await CountAsync(
            connectionString,
            "SELECT count(*) FROM libraries.library_change_journal WHERE account_id = @account_id;",
            timeout.Token,
            ("account_id", accountId)));
        Assert.Equal(0, await CountAsync(
            connectionString,
            "SELECT count(*) FROM libraries.library_memberships WHERE account_id = @account_id;",
            timeout.Token,
            ("account_id", accountId)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateOwner_AllocatesFirstVersionAndUpsertsJournal()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid ownerAccountId = Guid.CreateVersion7();
        Guid ownerSessionId = await InsertAccountAsync(connectionString, ownerAccountId, "SyncOwner", isInstanceAdmin: false, timeout.Token);

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var createLibrary = scope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult result = await createLibrary.CreateAsync(
            Actor(ownerAccountId, ownerSessionId),
            Guid.CreateVersion7(),
            "Owner sync library",
            null,
            isVisibleOnProfile: false,
            timeout.Token);

        Assert.Equal(CreateLibraryStatus.Created, result.Status);
        Guid libraryId = result.Library!.Id;

        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, ownerAccountId, timeout.Token));
        Assert.Equal(1, await ReadMembershipSyncVersionAsync(connectionString, libraryId, ownerAccountId, timeout.Token));
        (string State, long Version, DateTimeOffset? ExpiresAt) journal =
            await ReadJournalAsync(connectionString, ownerAccountId, libraryId, timeout.Token);
        Assert.Equal("Upserted", journal.State);
        Assert.Equal(1, journal.Version);
        Assert.Null(journal.ExpiresAt);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DuplicateCreationRequest_ReplaysWithoutConsumingANewVersion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid ownerAccountId = Guid.CreateVersion7();
        Guid ownerSessionId = await InsertAccountAsync(connectionString, ownerAccountId, "ReplayOwner", isInstanceAdmin: false, timeout.Token);
        Guid requestId = Guid.CreateVersion7();

        await using AsyncServiceScope firstScope = services.CreateAsyncScope();
        var firstCreate = firstScope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult first = await firstCreate.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), requestId, "Replay library", null, false, timeout.Token);
        Assert.Equal(CreateLibraryStatus.Created, first.Status);

        await using AsyncServiceScope secondScope = services.CreateAsyncScope();
        var secondCreate = secondScope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult replay = await secondCreate.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), requestId, "Replay library", null, false, timeout.Token);

        Assert.Equal(CreateLibraryStatus.Replayed, replay.Status);
        Assert.Equal(first.Library!.Id, replay.Library!.Id);
        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, ownerAccountId, timeout.Token));
        Assert.Equal(1, await ReadMembershipSyncVersionAsync(connectionString, first.Library.Id, ownerAccountId, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AcceptExistingAccountInvitation_AllocatesNextVersionForInvitedAccount()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid ownerAccountId = Guid.CreateVersion7();
        Guid inviteeAccountId = Guid.CreateVersion7();
        Guid ownerSessionId = await InsertAccountAsync(connectionString, ownerAccountId, "InviteOwner", isInstanceAdmin: false, timeout.Token);
        Guid inviteeSessionId = await InsertAccountAsync(connectionString, inviteeAccountId, "InviteeAccount", isInstanceAdmin: false, timeout.Token);

        await using AsyncServiceScope createScope = services.CreateAsyncScope();
        var createLibrary = createScope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult library = await createLibrary.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), Guid.CreateVersion7(), "Invitable library", null, false, timeout.Token);
        Guid libraryId = library.Library!.Id;

        await using AsyncServiceScope inviteScope = services.CreateAsyncScope();
        var invitationManagement = inviteScope.ServiceProvider.GetRequiredService<LibraryInvitationManagementService>();
        CreateInvitationResult invitation = await invitationManagement.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), libraryId, Guid.CreateVersion7(), "Editor", timeout.Token);
        Assert.Equal(CreateInvitationStatus.Created, invitation.Status);

        await using AsyncServiceScope acceptScope = services.CreateAsyncScope();
        var acceptance = acceptScope.ServiceProvider.GetRequiredService<LibraryInvitationAcceptanceService>();
        AcceptInvitationResult accepted = await acceptance.AcceptExistingAsync(
            Actor(inviteeAccountId, inviteeSessionId), invitation.Invitation!.Credential, "test-client", timeout.Token);

        Assert.Equal(AcceptInvitationStatus.Accepted, accepted.Status);
        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, inviteeAccountId, timeout.Token));
        Assert.Equal(1, await ReadMembershipSyncVersionAsync(connectionString, libraryId, inviteeAccountId, timeout.Token));
        (string State, long Version, DateTimeOffset? ExpiresAt) journal =
            await ReadJournalAsync(connectionString, inviteeAccountId, libraryId, timeout.Token);
        Assert.Equal("Upserted", journal.State);
        Assert.Equal(1, journal.Version);

        // Owner's own version sequence (allocated at library creation) is unaffected.
        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, ownerAccountId, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AcceptNewAccountInvitation_AllocatesFirstVersionForProvisionedAccount()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid ownerAccountId = Guid.CreateVersion7();
        Guid ownerSessionId = await InsertAccountAsync(connectionString, ownerAccountId, "AdminOwner", isInstanceAdmin: true, timeout.Token);

        await using AsyncServiceScope createScope = services.CreateAsyncScope();
        var createLibrary = createScope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult library = await createLibrary.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), Guid.CreateVersion7(), "Onboarding library", null, false, timeout.Token);
        Guid libraryId = library.Library!.Id;

        await using AsyncServiceScope inviteScope = services.CreateAsyncScope();
        var invitationManagement = inviteScope.ServiceProvider.GetRequiredService<LibraryInvitationManagementService>();
        CreateInvitationResult invitation = await invitationManagement.CreateAsync(
            Actor(ownerAccountId, ownerSessionId), libraryId, Guid.CreateVersion7(), "Viewer", timeout.Token);
        Assert.Equal(CreateInvitationStatus.Created, invitation.Status);
        Assert.True(invitation.Invitation!.AllowsAccountCreation);

        await using AsyncServiceScope acceptScope = services.CreateAsyncScope();
        var acceptance = acceptScope.ServiceProvider.GetRequiredService<LibraryInvitationAcceptanceService>();
        AcceptNewInvitationResult accepted = await acceptance.AcceptNewAsync(
            invitation.Invitation.Credential,
            "NewInvitedMember",
            "correct horse battery staple",
            "test-client",
            timeout.Token);

        Assert.Equal(AcceptNewInvitationStatus.Accepted, accepted.Status);
        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, accepted.AccountId, timeout.Token));
        Assert.Equal(1, await ReadMembershipSyncVersionAsync(connectionString, libraryId, accepted.AccountId, timeout.Token));
        (string State, long Version, DateTimeOffset? ExpiresAt) journal =
            await ReadJournalAsync(connectionString, accepted.AccountId, libraryId, timeout.Token);
        Assert.Equal("Upserted", journal.State);
        Assert.Equal(1, journal.Version);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ChangeRole_AllocatesVersion_AndNoOpDoesNotBumpVersion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        (Guid ownerAccountId, Guid ownerSessionId, Guid libraryId, Guid memberAccountId) =
            await SeedLibraryWithMemberAsync(services, connectionString, "Editor", timeout.Token);

        // The member's own account version sequence starts at 1 when they
        // accept the invitation (independent of the owner's sequence).
        Assert.Equal(1, await ReadAccountVersionAsync(connectionString, memberAccountId, timeout.Token));
        await using AsyncServiceScope changeScope = services.CreateAsyncScope();
        var members = changeScope.ServiceProvider.GetRequiredService<LibraryMemberManagementService>();
        MemberMutationResult changed = await members.ChangeRoleAsync(
            Actor(ownerAccountId, ownerSessionId), libraryId, memberAccountId, "Admin", timeout.Token);
        Assert.Equal(MemberMutationResult.Succeeded, changed);
        Assert.Equal(2, await ReadAccountVersionAsync(connectionString, memberAccountId, timeout.Token));
        Assert.Equal(2, await ReadMembershipSyncVersionAsync(connectionString, libraryId, memberAccountId, timeout.Token));

        await using AsyncServiceScope noOpScope = services.CreateAsyncScope();
        var noOpMembers = noOpScope.ServiceProvider.GetRequiredService<LibraryMemberManagementService>();
        MemberMutationResult noOp = await noOpMembers.ChangeRoleAsync(
            Actor(ownerAccountId, ownerSessionId), libraryId, memberAccountId, "Admin", timeout.Token);

        Assert.Equal(MemberMutationResult.Succeeded, noOp);
        Assert.Equal(2, await ReadAccountVersionAsync(connectionString, memberAccountId, timeout.Token));
        Assert.Equal(2, await ReadMembershipSyncVersionAsync(connectionString, libraryId, memberAccountId, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RemoveMember_AllocatesVersionAndWritesContentFreeTombstone()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        (Guid ownerAccountId, Guid ownerSessionId, Guid libraryId, Guid memberAccountId) =
            await SeedLibraryWithMemberAsync(services, connectionString, "Viewer", timeout.Token);

        await using AsyncServiceScope removeScope = services.CreateAsyncScope();
        var members = removeScope.ServiceProvider.GetRequiredService<LibraryMemberManagementService>();
        MemberMutationResult removed = await members.RemoveAsync(
            Actor(ownerAccountId, ownerSessionId), libraryId, memberAccountId, timeout.Token);

        Assert.Equal(MemberMutationResult.Succeeded, removed);
        Assert.Equal(2, await ReadAccountVersionAsync(connectionString, memberAccountId, timeout.Token));
        Assert.Equal(
            0,
            await CountAsync(
                connectionString,
                "SELECT count(*) FROM libraries.library_memberships WHERE library_id = @library_id AND account_id = @account_id;",
                timeout.Token,
                ("library_id", libraryId),
                ("account_id", memberAccountId)));
        (string State, long Version, DateTimeOffset? ExpiresAt) journal =
            await ReadJournalAsync(connectionString, memberAccountId, libraryId, timeout.Token);
        Assert.Equal("Removed", journal.State);
        Assert.Equal(2, journal.Version);
        Assert.NotNull(journal.ExpiresAt);
        Assert.True(journal.ExpiresAt >= DateTimeOffset.UtcNow + TimeSpan.FromDays(34));
        Assert.True(journal.ExpiresAt <= DateTimeOffset.UtcNow + TimeSpan.FromDays(36));
    }

    [Theory]
    [InlineData("CreateOwner")]
    [InlineData("CreateInvited")]
    [InlineData("ChangeRole")]
    [InlineData("Remove")]
    [Trait("Category", "Integration")]
    public async Task WriterOperations_RollBackTogetherWithMembershipAndAccountState(string operation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = await StartDatabaseAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid accountId = Guid.CreateVersion7();
        await InsertAccountAsync(connectionString, accountId, "RollbackAccount", isInstanceAdmin: false, timeout.Token);
        Guid libraryId = Guid.CreateVersion7();
        await InsertAccountAsync(connectionString, Guid.CreateVersion7(), "RollbackLibraryOwner", isInstanceAdmin: false, timeout.Token);
        await InsertLibraryAsync(connectionString, libraryId, accountId, timeout.Token);

        bool requiresExistingMembership = operation is "ChangeRole" or "Remove";
        if (requiresExistingMembership)
        {
            await InsertMembershipAsync(connectionString, libraryId, accountId, "Editor", timeout.Token);
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        var writer = new LibrarySyncMutationWriter(context);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using (IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(timeout.Token))
        {
            switch (operation)
            {
                case "CreateOwner":
                    await writer.CreateOwnerAsync(libraryId, accountId, now, now, timeout.Token);
                    break;
                case "CreateInvited":
                    await writer.CreateInvitedAsync(libraryId, accountId, LibraryRole.Viewer, now, now, timeout.Token);
                    break;
                case "ChangeRole":
                    {
                        LibraryMembership membership = await LockMembershipAsync(context, libraryId, accountId, timeout.Token);
                        await writer.ChangeRoleAsync(membership, LibraryRole.Admin, now, timeout.Token);
                        break;
                    }
                case "Remove":
                    {
                        LibraryMembership membership = await LockMembershipAsync(context, libraryId, accountId, timeout.Token);
                        await writer.RemoveAsync(membership, now, timeout.Token);
                        break;
                    }
            }

            await context.SaveChangesAsync(timeout.Token);
            await transaction.RollbackAsync(timeout.Token);
        }

        Assert.Equal(0, await CountAsync(
            connectionString,
            "SELECT count(*) FROM libraries.account_library_sync_states WHERE account_id = @account_id;",
            timeout.Token,
            ("account_id", accountId)));
        Assert.Equal(0, await CountAsync(
            connectionString,
            "SELECT count(*) FROM libraries.library_change_journal WHERE account_id = @account_id AND library_id = @library_id;",
            timeout.Token,
            ("account_id", accountId),
            ("library_id", libraryId)));

        if (requiresExistingMembership)
        {
            // The pre-existing membership survives with its original role and sync_version.
            Assert.Equal(1, await CountAsync(
                connectionString,
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE library_id = @library_id AND account_id = @account_id
                  AND role = 'Editor' AND sync_version = 0;
                """,
                timeout.Token,
                ("library_id", libraryId),
                ("account_id", accountId)));
        }
        else
        {
            Assert.Equal(0, await CountAsync(
                connectionString,
                "SELECT count(*) FROM libraries.library_memberships WHERE library_id = @library_id AND account_id = @account_id;",
                timeout.Token,
                ("library_id", libraryId),
                ("account_id", accountId)));
        }
    }

    private static async Task<LibraryMembership> LockMembershipAsync(
        LegivumDbContext context,
        Guid libraryId,
        Guid accountId,
        CancellationToken cancellationToken) =>
        await context.Set<LibraryMembership>()
            .FromSqlInterpolated(
                $"""
                SELECT *
                FROM libraries.library_memberships
                WHERE library_id = {libraryId} AND account_id = {accountId}
                FOR UPDATE
                """)
            .SingleAsync(cancellationToken);

    private static async Task<(
        Guid OwnerAccountId,
        Guid OwnerSessionId,
        Guid LibraryId,
        Guid MemberAccountId)> SeedLibraryWithMemberAsync(
        ServiceProvider services,
        string connectionString,
        string role,
        CancellationToken cancellationToken)
    {
        Guid ownerAccountId = Guid.CreateVersion7();
        Guid memberAccountId = Guid.CreateVersion7();
        Guid ownerSessionId = await InsertAccountAsync(
            connectionString,
            ownerAccountId,
            "SeedOwner" + Guid.NewGuid().ToString("N")[..8],
            isInstanceAdmin: false,
            cancellationToken);
        Guid memberSessionId = await InsertAccountAsync(
            connectionString,
            memberAccountId,
            "SeedMember" + Guid.NewGuid().ToString("N")[..8],
            isInstanceAdmin: false,
            cancellationToken);

        await using AsyncServiceScope createScope = services.CreateAsyncScope();
        var createLibrary = createScope.ServiceProvider.GetRequiredService<CreateLibraryService>();
        CreateLibraryResult library = await createLibrary.CreateAsync(
            Actor(ownerAccountId, ownerSessionId),
            Guid.CreateVersion7(),
            "Seeded library",
            null,
            false,
            cancellationToken);
        Guid libraryId = library.Library!.Id;

        await using AsyncServiceScope inviteScope = services.CreateAsyncScope();
        var invitationManagement = inviteScope.ServiceProvider.GetRequiredService<LibraryInvitationManagementService>();
        CreateInvitationResult invitation = await invitationManagement.CreateAsync(
            Actor(ownerAccountId, ownerSessionId),
            libraryId,
            Guid.CreateVersion7(),
            role,
            cancellationToken);

        await using AsyncServiceScope acceptScope = services.CreateAsyncScope();
        var acceptance = acceptScope.ServiceProvider.GetRequiredService<LibraryInvitationAcceptanceService>();
        AcceptInvitationResult accepted = await acceptance.AcceptExistingAsync(
            Actor(memberAccountId, memberSessionId),
            invitation.Invitation!.Credential,
            "test-client",
            cancellationToken);
        Assert.Equal(AcceptInvitationStatus.Accepted, accepted.Status);

        return (ownerAccountId, ownerSessionId, libraryId, memberAccountId);
    }

    private static AuthenticatedRequestActor Actor(Guid accountId, Guid sessionId) =>
        new(accountId, sessionId, IsInstanceAdmin: false);

    private static async Task<Guid> InsertSessionAsync(
        string connectionString,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        Guid sessionId = Guid.CreateVersion7();
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO identity.web_sessions
                (id, account_id, token_hash, token_version, created_at,
                 last_seen_at, idle_expires_at, absolute_expires_at)
            VALUES
                (@id, @account_id, @token_hash, 1, NOW(),
                 NOW(), NOW() + INTERVAL '1 hour', NOW() + INTERVAL '1 day');
            """,
            cancellationToken,
            ("id", sessionId),
            ("account_id", accountId),
            ("token_hash", System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        return sessionId;
    }

    private static async Task<PostgreSqlContainer> StartDatabaseAsync(CancellationToken cancellationToken)
    {
        PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(cancellationToken);
        return database;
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
        services.AddSyncModule();
        return services.BuildServiceProvider();
    }

    private static async Task<Guid> InsertAccountAsync(
        string connectionString,
        Guid accountId,
        string username,
        bool isInstanceAdmin,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            connectionString,
            """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, @username, upper(@username), 'Active', @is_instance_admin,
                 @security_stamp, NOW(), NOW());
            """,
            cancellationToken,
            ("id", accountId),
            ("username", username),
            ("is_instance_admin", isInstanceAdmin),
            ("security_stamp", Guid.NewGuid()));
        return await InsertSessionAsync(connectionString, accountId, cancellationToken);
    }

    private static Task InsertLibraryAsync(
        string connectionString,
        Guid libraryId,
        Guid creatorAccountId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@id, 'Rollback fixture library', @account_id, @request_id, NOW(), NOW());
            """,
            cancellationToken,
            ("id", libraryId),
            ("account_id", creatorAccountId),
            ("request_id", Guid.CreateVersion7()));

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
                (library_id, account_id, role, joined_at, sync_version)
            VALUES (@library_id, @account_id, @role, NOW(), 0);
            """,
            cancellationToken,
            ("library_id", libraryId),
            ("account_id", accountId),
            ("role", role));

    private static async Task<long> ReadAccountVersionAsync(
        string connectionString,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        object? result = await ExecuteScalarAsync(
            connectionString,
            "SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account_id;",
            cancellationToken,
            ("account_id", accountId));
        return Assert.IsType<long>(result);
    }

    private static async Task<long> ReadMembershipSyncVersionAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        object? result = await ExecuteScalarAsync(
            connectionString,
            """
            SELECT sync_version
            FROM libraries.library_memberships
            WHERE library_id = @library_id AND account_id = @account_id;
            """,
            cancellationToken,
            ("library_id", libraryId),
            ("account_id", accountId));
        return Assert.IsType<long>(result);
    }

    private static async Task<(string State, long Version, DateTimeOffset? ExpiresAt)> ReadJournalAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT state, version, removed_expires_at
            FROM libraries.library_change_journal
            WHERE account_id = @account_id AND library_id = @library_id;
            """,
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("library_id", libraryId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        bool hasRow = await reader.ReadAsync(cancellationToken);
        Assert.True(hasRow, "Expected a compact library change journal row.");
        return (
            reader.GetString(0),
            reader.GetInt64(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2));
    }

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        object? result = await ExecuteScalarAsync(connectionString, sql, cancellationToken, parameters);
        return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<object?> ExecuteScalarAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
