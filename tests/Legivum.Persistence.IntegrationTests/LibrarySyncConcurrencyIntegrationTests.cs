using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Members;
using Legivum.Modules.Reading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibrarySyncConcurrencyIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const string TestApplicationName = "legivum-sync-concurrency";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TwoLibrariesForSameAccount_SerializeVersionsWithoutDeadlock()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        AuthenticatedRequestActor owner = await fixture.CreateAccountAsync(
            "ConcurrentOwner",
            timeout.Token);
        AuthenticatedRequestActor member = await fixture.CreateAccountAsync(
            "ConcurrentMember",
            timeout.Token);
        Guid firstLibraryId = await fixture.CreateLibraryAsync(owner, "First library", timeout.Token);
        Guid secondLibraryId = await fixture.CreateLibraryAsync(owner, "Second library", timeout.Token);
        await fixture.GrantAsync(owner, member, firstLibraryId, "Viewer", timeout.Token);
        await fixture.GrantAsync(owner, member, secondLibraryId, "Viewer", timeout.Token);
        Assert.Equal(2, await fixture.ReadCurrentVersionAsync(member.AccountId, timeout.Token));

        await using NpgsqlConnection barrierConnection = await fixture.OpenControlConnectionAsync(
            timeout.Token);
        await using NpgsqlTransaction barrier = await barrierConnection.BeginTransactionAsync(timeout.Token);
        await TestFixture.LockAccountStateAsync(
            barrierConnection,
            barrier,
            member.AccountId,
            timeout.Token);

        Task<MemberMutationResult> first = fixture.ChangeRoleAsync(
            owner,
            firstLibraryId,
            member.AccountId,
            "Admin",
            timeout.Token);
        Task<MemberMutationResult> second = fixture.ChangeRoleAsync(
            owner,
            secondLibraryId,
            member.AccountId,
            "Editor",
            timeout.Token);
        await fixture.WaitForBlockedSessionsAsync(2, timeout.Token);
        await barrier.CommitAsync(timeout.Token);

        MemberMutationResult[] results = await Task.WhenAll(first, second);

        Assert.All(results, result => Assert.Equal(MemberMutationResult.Succeeded, result));
        Assert.Equal(4, await fixture.ReadCurrentVersionAsync(member.AccountId, timeout.Token));
        Assert.Equal(
            2,
            await fixture.CountAsync(
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE account_id = @account_id
                  AND library_id IN (@first_library_id, @second_library_id)
                  AND sync_version IN (3, 4);
                """,
                timeout.Token,
                ("account_id", member.AccountId),
                ("first_library_id", firstLibraryId),
                ("second_library_id", secondLibraryId)));
        Assert.Equal(
            2,
            await fixture.CountAsync(
                """
                SELECT count(DISTINCT version)
                FROM libraries.library_change_journal
                WHERE account_id = @account_id
                  AND library_id IN (@first_library_id, @second_library_id)
                  AND version IN (3, 4)
                  AND state = 'Upserted';
                """,
                timeout.Token,
                ("account_id", member.AccountId),
                ("first_library_id", firstLibraryId),
                ("second_library_id", secondLibraryId)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task InvitationAcceptanceAndRemoval_SerializeWithoutDeadlock()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        AuthenticatedRequestActor owner = await fixture.CreateAccountAsync(
            "InvitationRaceOwner",
            timeout.Token);
        AuthenticatedRequestActor member = await fixture.CreateAccountAsync(
            "InvitationRaceMember",
            timeout.Token);
        Guid currentLibraryId = await fixture.CreateLibraryAsync(
            owner,
            "Current membership",
            timeout.Token);
        Guid grantedLibraryId = await fixture.CreateLibraryAsync(
            owner,
            "Concurrent grant",
            timeout.Token);
        await fixture.GrantAsync(owner, member, currentLibraryId, "Editor", timeout.Token);
        string credential = await fixture.CreateInvitationAsync(
            owner,
            grantedLibraryId,
            "Viewer",
            timeout.Token);
        Assert.Equal(1, await fixture.ReadCurrentVersionAsync(member.AccountId, timeout.Token));

        await using NpgsqlConnection barrierConnection = await fixture.OpenControlConnectionAsync(
            timeout.Token);
        await using NpgsqlTransaction barrier = await barrierConnection.BeginTransactionAsync(timeout.Token);
        await TestFixture.LockAccountStateAsync(
            barrierConnection,
            barrier,
            member.AccountId,
            timeout.Token);

        Task<AcceptInvitationResult> acceptance = fixture.AcceptAsync(
            member,
            credential,
            timeout.Token);
        Task<MemberMutationResult> removal = fixture.RemoveAsync(
            owner,
            currentLibraryId,
            member.AccountId,
            timeout.Token);
        await fixture.WaitForBlockedSessionsAsync(2, timeout.Token);
        await barrier.CommitAsync(timeout.Token);

        AcceptInvitationResult accepted = await acceptance;
        MemberMutationResult removed = await removal;

        Assert.Equal(AcceptInvitationStatus.Accepted, accepted.Status);
        Assert.Equal(MemberMutationResult.Succeeded, removed);
        Assert.Equal(3, await fixture.ReadCurrentVersionAsync(member.AccountId, timeout.Token));
        Assert.Equal(
            1,
            await fixture.CountAsync(
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE account_id = @account_id
                  AND library_id = @granted_library_id
                  AND role = 'Viewer'
                  AND sync_version IN (2, 3);
                """,
                timeout.Token,
                ("account_id", member.AccountId),
                ("granted_library_id", grantedLibraryId)));
        Assert.Equal(
            0,
            await fixture.CountAsync(
                """
                SELECT count(*)
                FROM libraries.library_memberships
                WHERE account_id = @account_id AND library_id = @current_library_id;
                """,
                timeout.Token,
                ("account_id", member.AccountId),
                ("current_library_id", currentLibraryId)));
        Assert.Equal(
            2,
            await fixture.CountAsync(
                """
                SELECT count(DISTINCT version)
                FROM libraries.library_change_journal
                WHERE account_id = @account_id
                  AND library_id IN (@current_library_id, @granted_library_id)
                  AND version IN (2, 3);
                """,
                timeout.Token,
                ("account_id", member.AccountId),
                ("current_library_id", currentLibraryId),
                ("granted_library_id", grantedLibraryId)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BaselineBarrier_WithGrantRoleAndRemoval_RequiresLosslessCatchUp()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        AuthenticatedRequestActor owner = await fixture.CreateAccountAsync(
            "BaselineRaceOwner",
            timeout.Token);
        AuthenticatedRequestActor member = await fixture.CreateAccountAsync(
            "BaselineRaceMember",
            timeout.Token);
        Guid libraryId = await fixture.CreateLibraryAsync(owner, "Racing baseline", timeout.Token);
        string credential = await fixture.CreateInvitationAsync(
            owner,
            libraryId,
            "Viewer",
            timeout.Token);
        await fixture.EnsureAccountStateAsync(member.AccountId, timeout.Token);

        long grantAnchor = await fixture.RunCaptureBeforeMutationAsync(
            member.AccountId,
            async () =>
            {
                AcceptInvitationResult result = await fixture.AcceptAsync(
                    member,
                    credential,
                    timeout.Token);
                Assert.Equal(AcceptInvitationStatus.Accepted, result.Status);
            },
            timeout.Token);
        LibraryPullCatchUp grant = await fixture.ReadCatchUpAsync(
            member.AccountId,
            libraryId,
            grantAnchor,
            timeout.Token);
        Assert.Equal(0, grantAnchor);
        Assert.Empty(grant.Baseline.Items);
        LibraryPullChange granted = Assert.Single(grant.Changes.Items);
        Assert.Equal(LibraryPullChangeKind.Upserted, granted.Kind);
        Assert.Equal("Viewer", granted.Projection!.Role);
        Assert.Equal(1, granted.Version);

        long roleAnchor = await fixture.RunCaptureBeforeMutationAsync(
            member.AccountId,
            async () => Assert.Equal(
                MemberMutationResult.Succeeded,
                await fixture.ChangeRoleAsync(
                    owner,
                    libraryId,
                    member.AccountId,
                    "Admin",
                    timeout.Token)),
            timeout.Token);
        LibraryPullCatchUp role = await fixture.ReadCatchUpAsync(
            member.AccountId,
            libraryId,
            roleAnchor,
            timeout.Token);
        Assert.Equal(1, roleAnchor);
        Assert.Empty(role.Baseline.Items);
        LibraryPullChange roleChanged = Assert.Single(role.Changes.Items);
        Assert.Equal(LibraryPullChangeKind.Upserted, roleChanged.Kind);
        Assert.Equal("Admin", roleChanged.Projection!.Role);
        Assert.Equal(2, roleChanged.Version);

        long removeAnchor = await fixture.RunCaptureBeforeMutationAsync(
            member.AccountId,
            async () => Assert.Equal(
                MemberMutationResult.Succeeded,
                await fixture.RemoveAsync(
                    owner,
                    libraryId,
                    member.AccountId,
                    timeout.Token)),
            timeout.Token);
        LibraryPullCatchUp removal = await fixture.ReadCatchUpAsync(
            member.AccountId,
            libraryId,
            removeAnchor,
            timeout.Token);
        Assert.Equal(2, removeAnchor);
        Assert.Empty(removal.Baseline.Items);
        LibraryPullChange removed = Assert.Single(removal.Changes.Items);
        Assert.Equal(LibraryPullChangeKind.Removed, removed.Kind);
        Assert.Null(removed.Projection);
        Assert.Equal(3, removed.Version);
        Assert.Equal(3, await fixture.ReadCurrentVersionAsync(member.AccountId, timeout.Token));
    }

    private sealed record LibraryPullCatchUp(
        LibraryPullBaselinePage Baseline,
        LibraryPullChangePage Changes);

    private sealed class TestFixture : IAsyncDisposable
    {
        private readonly PostgreSqlContainer database;
        private readonly string controlConnectionString;

        private TestFixture(
            PostgreSqlContainer database,
            string controlConnectionString,
            ServiceProvider services)
        {
            this.database = database;
            this.controlConnectionString = controlConnectionString;
            Services = services;
        }

        private ServiceProvider Services { get; }

        internal static async Task<TestFixture> CreateAsync(CancellationToken cancellationToken)
        {
            PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
                .WithDatabase("legivum")
                .WithUsername("legivum_test")
                .WithPassword(Guid.NewGuid().ToString("N"))
                .Build();
            await database.StartAsync(cancellationToken);
            string controlConnectionString = database.GetConnectionString();
            var serviceConnection = new NpgsqlConnectionStringBuilder(controlConnectionString)
            {
                ApplicationName = TestApplicationName,
                Options = "-c lock_timeout=2000 -c statement_timeout=10000",
            };
            ServiceProvider services = BuildServices(serviceConnection.ConnectionString);
            await MigrationRunner.RunAsync(services, cancellationToken);
            return new TestFixture(database, controlConnectionString, services);
        }

        internal async Task<AuthenticatedRequestActor> CreateAccountAsync(
            string username,
            CancellationToken cancellationToken)
        {
            Guid accountId = Guid.CreateVersion7();
            Guid sessionId = Guid.CreateVersion7();
            await ExecuteAsync(
                """
                INSERT INTO identity.accounts
                    (id, username, normalized_username, status, is_instance_admin,
                     security_stamp, created_at, updated_at)
                VALUES
                    (@account_id, @username, upper(@username), 'Active', FALSE,
                     @security_stamp, NOW(), NOW());
                INSERT INTO identity.web_sessions
                    (id, account_id, token_hash, token_version, created_at,
                     last_seen_at, idle_expires_at, absolute_expires_at)
                VALUES
                    (@session_id, @account_id, @token_hash, 1, NOW(), NOW(),
                     NOW() + INTERVAL '1 hour', NOW() + INTERVAL '1 day');
                """,
                cancellationToken,
                ("account_id", accountId),
                ("username", username),
                ("security_stamp", Guid.NewGuid()),
                ("session_id", sessionId),
                ("token_hash", System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            return new AuthenticatedRequestActor(accountId, sessionId, IsInstanceAdmin: false);
        }

        internal async Task<Guid> CreateLibraryAsync(
            AuthenticatedRequestActor owner,
            string name,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<CreateLibraryService>();
            CreateLibraryResult result = await service.CreateAsync(
                owner,
                Guid.CreateVersion7(),
                name,
                null,
                isVisibleOnProfile: false,
                cancellationToken);
            Assert.Equal(CreateLibraryStatus.Created, result.Status);
            return result.Library!.Id;
        }

        internal async Task<string> CreateInvitationAsync(
            AuthenticatedRequestActor owner,
            Guid libraryId,
            string role,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<LibraryInvitationManagementService>();
            CreateInvitationResult result = await service.CreateAsync(
                owner,
                libraryId,
                Guid.CreateVersion7(),
                role,
                cancellationToken);
            Assert.Equal(CreateInvitationStatus.Created, result.Status);
            return result.Invitation!.Credential;
        }

        internal async Task GrantAsync(
            AuthenticatedRequestActor owner,
            AuthenticatedRequestActor member,
            Guid libraryId,
            string role,
            CancellationToken cancellationToken)
        {
            string credential = await CreateInvitationAsync(
                owner,
                libraryId,
                role,
                cancellationToken);
            AcceptInvitationResult result = await AcceptAsync(member, credential, cancellationToken);
            Assert.Equal(AcceptInvitationStatus.Accepted, result.Status);
        }

        internal async Task<AcceptInvitationResult> AcceptAsync(
            AuthenticatedRequestActor member,
            string credential,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<LibraryInvitationAcceptanceService>();
            return await service.AcceptExistingAsync(
                member,
                credential,
                "concurrency-test",
                cancellationToken);
        }

        internal async Task<MemberMutationResult> ChangeRoleAsync(
            AuthenticatedRequestActor owner,
            Guid libraryId,
            Guid memberAccountId,
            string role,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<LibraryMemberManagementService>();
            return await service.ChangeRoleAsync(
                owner,
                libraryId,
                memberAccountId,
                role,
                cancellationToken);
        }

        internal async Task<MemberMutationResult> RemoveAsync(
            AuthenticatedRequestActor owner,
            Guid libraryId,
            Guid memberAccountId,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<LibraryMemberManagementService>();
            return await service.RemoveAsync(
                owner,
                libraryId,
                memberAccountId,
                cancellationToken);
        }

        internal async Task<long> RunCaptureBeforeMutationAsync(
            Guid accountId,
            Func<Task> mutation,
            CancellationToken cancellationToken)
        {
            await using NpgsqlConnection barrierConnection = await OpenControlConnectionAsync(
                cancellationToken);
            await using NpgsqlTransaction barrier = await barrierConnection.BeginTransactionAsync(
                cancellationToken);
            await LockAccountStateAsync(
                barrierConnection,
                barrier,
                accountId,
                cancellationToken);

            Task<long> capture = CaptureAnchorAsync(accountId, cancellationToken);
            await WaitForBlockedSessionsAsync(1, cancellationToken);
            Task mutationTask = mutation();
            await WaitForBlockedSessionsAsync(2, cancellationToken);
            await barrier.CommitAsync(cancellationToken);

            await Task.WhenAll(capture, mutationTask);
            return capture.Result;
        }

        internal async Task<LibraryPullCatchUp> ReadCatchUpAsync(
            Guid accountId,
            Guid libraryId,
            long anchor,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
            LibraryPullBaselinePage baseline = await reader.ReadBaselineAsync(
                accountId,
                anchor,
                afterLibraryId: null,
                limit: 10,
                cancellationToken);
            long target = await reader.ReadCurrentVersionAsync(accountId, cancellationToken);
            LibraryPullChangePage changes = await reader.ReadChangesAsync(
                accountId,
                anchor,
                target,
                limit: 10,
                cancellationToken);
            Assert.All(
                baseline.Items,
                item => Assert.Equal(libraryId, item.LibraryId));
            Assert.All(
                changes.Items,
                item => Assert.Equal(libraryId, item.LibraryId));
            return new LibraryPullCatchUp(baseline, changes);
        }

        internal Task EnsureAccountStateAsync(
            Guid accountId,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                INSERT INTO libraries.account_library_sync_states (account_id, current_version)
                VALUES (@account_id, 0)
                ON CONFLICT (account_id) DO NOTHING;
                """,
                cancellationToken,
                ("account_id", accountId));

        internal async Task<long> ReadCurrentVersionAsync(
            Guid accountId,
            CancellationToken cancellationToken)
        {
            object? value = await ExecuteScalarAsync(
                """
                SELECT current_version
                FROM libraries.account_library_sync_states
                WHERE account_id = @account_id;
                """,
                cancellationToken,
                ("account_id", accountId));
            return Assert.IsType<long>(value);
        }

        internal async Task<int> CountAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            object? value = await ExecuteScalarAsync(sql, cancellationToken, parameters);
            return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        internal async Task<NpgsqlConnection> OpenControlConnectionAsync(
            CancellationToken cancellationToken)
        {
            var connection = new NpgsqlConnection(controlConnectionString);
            await connection.OpenAsync(cancellationToken);
            return connection;
        }

        internal static async Task LockAccountStateAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            Guid accountId,
            CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT current_version
                FROM libraries.account_library_sync_states
                WHERE account_id = @account_id
                FOR UPDATE;
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("account_id", accountId);
            Assert.NotNull(await command.ExecuteScalarAsync(cancellationToken));
        }

        internal async Task WaitForBlockedSessionsAsync(
            int minimumCount,
            CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
            while (DateTimeOffset.UtcNow < deadline)
            {
                object? value = await ExecuteScalarAsync(
                    """
                    SELECT count(*)
                    FROM pg_stat_activity
                    WHERE application_name = @application_name
                      AND wait_event_type = 'Lock';
                    """,
                    cancellationToken,
                    ("application_name", TestApplicationName));
                if (Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture) >= minimumCount)
                {
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
            }

            throw new Xunit.Sdk.XunitException(
                $"Expected at least {minimumCount} PostgreSQL sessions blocked on locks.");
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            await database.DisposeAsync();
        }

        private async Task<long> CaptureAnchorAsync(
            Guid accountId,
            CancellationToken cancellationToken)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
            return await reader.CaptureAnchorAsync(accountId, cancellationToken);
        }

        private async Task<object?> ExecuteScalarAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            await using NpgsqlConnection connection = await OpenControlConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach ((string name, object value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }
            return await command.ExecuteScalarAsync(cancellationToken);
        }

        private async Task ExecuteAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            await using NpgsqlConnection connection = await OpenControlConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach ((string name, object value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }
            await command.ExecuteNonQueryAsync(cancellationToken);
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
    }
}
