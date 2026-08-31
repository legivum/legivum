using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibraryPullProjectionIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Baseline_IsAccountScopedAscendingBounded_AndIncludesLegacyVersionZero()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        Guid accountId = Guid.CreateVersion7();
        Guid otherAccountId = Guid.CreateVersion7();
        await fixture.InsertAccountAsync(accountId, "BaselineAccount", timeout.Token);
        await fixture.InsertAccountAsync(otherAccountId, "OtherBaselineAccount", timeout.Token);

        Guid legacyLibraryId = Id(1);
        Guid currentLibraryId = Id(2);
        Guid aboveAnchorLibraryId = Id(3);
        Guid otherAccountLibraryId = Id(4);
        await fixture.InsertLibraryAsync(legacyLibraryId, accountId, "Legacy zero", timeout.Token);
        await fixture.InsertLibraryAsync(currentLibraryId, accountId, "Current one", timeout.Token);
        await fixture.InsertLibraryAsync(aboveAnchorLibraryId, accountId, "Above anchor", timeout.Token);
        await fixture.InsertLibraryAsync(otherAccountLibraryId, otherAccountId, "Other account", timeout.Token);
        await fixture.InsertMembershipAsync(legacyLibraryId, accountId, "Viewer", 0, timeout.Token);
        await fixture.InsertMembershipAsync(currentLibraryId, accountId, "Editor", 1, timeout.Token);
        await fixture.InsertMembershipAsync(aboveAnchorLibraryId, accountId, "Admin", 3, timeout.Token);
        await fixture.InsertMembershipAsync(otherAccountLibraryId, otherAccountId, "Viewer", 1, timeout.Token);
        await fixture.SetCurrentVersionAsync(accountId, 2, timeout.Token);
        await fixture.SetCurrentVersionAsync(otherAccountId, 1, timeout.Token);

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
        long anchor = await reader.CaptureAnchorAsync(accountId, timeout.Token);
        LibraryPullBaselinePage first = await reader.ReadBaselineAsync(
            accountId,
            anchor,
            afterLibraryId: null,
            limit: 1,
            timeout.Token);
        LibraryPullBaselinePage second = await reader.ReadBaselineAsync(
            accountId,
            anchor,
            first.LastLibraryId,
            limit: 1,
            timeout.Token);

        Assert.Equal(2, anchor);
        LibraryPullProjection legacy = Assert.Single(first.Items);
        Assert.Equal(legacyLibraryId, legacy.LibraryId);
        Assert.Equal("Legacy zero", legacy.Name);
        Assert.Equal(0, legacy.SyncVersion);
        Assert.True(first.HasMore);
        Assert.Equal(legacyLibraryId, first.LastLibraryId);

        LibraryPullProjection current = Assert.Single(second.Items);
        Assert.Equal(currentLibraryId, current.LibraryId);
        Assert.Equal("Editor", current.Role);
        Assert.Equal(1, current.SyncVersion);
        Assert.False(second.HasMore);
        Assert.Equal(currentLibraryId, second.LastLibraryId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Changes_AreAccountScopedAscendingBounded_AndHonorFixedTarget()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        Guid accountId = Guid.CreateVersion7();
        Guid otherAccountId = Guid.CreateVersion7();
        await fixture.InsertAccountAsync(accountId, "FeedAccount", timeout.Token);
        await fixture.InsertAccountAsync(otherAccountId, "OtherFeedAccount", timeout.Token);

        Guid firstLibraryId = Id(11);
        Guid secondLibraryId = Id(12);
        Guid aboveTargetLibraryId = Id(13);
        Guid otherAccountLibraryId = Id(14);
        await fixture.InsertLibraryAsync(firstLibraryId, accountId, "Feed one", timeout.Token);
        await fixture.InsertLibraryAsync(secondLibraryId, accountId, "Feed two", timeout.Token);
        await fixture.InsertLibraryAsync(aboveTargetLibraryId, accountId, "Feed three", timeout.Token);
        await fixture.InsertLibraryAsync(otherAccountLibraryId, otherAccountId, "Other feed", timeout.Token);
        await fixture.InsertMembershipAsync(firstLibraryId, accountId, "Viewer", 1, timeout.Token);
        await fixture.InsertMembershipAsync(secondLibraryId, accountId, "Editor", 2, timeout.Token);
        await fixture.InsertMembershipAsync(aboveTargetLibraryId, accountId, "Admin", 3, timeout.Token);
        await fixture.InsertMembershipAsync(otherAccountLibraryId, otherAccountId, "Viewer", 1, timeout.Token);
        await fixture.InsertJournalAsync(accountId, firstLibraryId, "Upserted", 1, timeout.Token);
        await fixture.InsertJournalAsync(accountId, secondLibraryId, "Upserted", 2, timeout.Token);
        await fixture.InsertJournalAsync(accountId, aboveTargetLibraryId, "Upserted", 3, timeout.Token);
        await fixture.InsertJournalAsync(otherAccountId, otherAccountLibraryId, "Upserted", 1, timeout.Token);
        await fixture.SetCurrentVersionAsync(accountId, 3, timeout.Token);
        await fixture.SetCurrentVersionAsync(otherAccountId, 1, timeout.Token);

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
        LibraryPullChangePage first = await reader.ReadChangesAsync(
            accountId,
            afterVersion: 0,
            targetVersion: 2,
            limit: 1,
            timeout.Token);
        LibraryPullChangePage second = await reader.ReadChangesAsync(
            accountId,
            afterVersion: first.LastVersion!.Value,
            targetVersion: 2,
            limit: 1,
            timeout.Token);

        LibraryPullChange firstChange = Assert.Single(first.Items);
        Assert.Equal(firstLibraryId, firstChange.LibraryId);
        Assert.Equal(1, firstChange.Version);
        Assert.Equal(LibraryPullChangeKind.Upserted, firstChange.Kind);
        Assert.NotNull(firstChange.Projection);
        Assert.True(first.HasMore);
        Assert.Equal(1, first.LastVersion);

        LibraryPullChange secondChange = Assert.Single(second.Items);
        Assert.Equal(secondLibraryId, secondChange.LibraryId);
        Assert.Equal(2, secondChange.Version);
        Assert.Equal("Editor", secondChange.Projection!.Role);
        Assert.False(second.HasMore);
        Assert.Equal(2, second.LastVersion);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RemovedChange_ContainsNoLibraryAuthoredProjectionContent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        Guid accountId = Guid.CreateVersion7();
        await fixture.InsertAccountAsync(accountId, "RemovedAccount", timeout.Token);
        Guid libraryId = Id(21);
        await fixture.InsertLibraryAsync(libraryId, accountId, "Private removed title", timeout.Token);
        await fixture.InsertJournalAsync(accountId, libraryId, "Removed", 1, timeout.Token);
        await fixture.SetCurrentVersionAsync(accountId, 1, timeout.Token);

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
        LibraryPullChangePage page = await reader.ReadChangesAsync(
            accountId,
            afterVersion: 0,
            targetVersion: 1,
            limit: 10,
            timeout.Token);

        LibraryPullChange change = Assert.Single(page.Items);
        Assert.Equal(libraryId, change.LibraryId);
        Assert.Equal(1, change.Version);
        Assert.Equal(LibraryPullChangeKind.Removed, change.Kind);
        Assert.Null(change.Projection);
        Assert.NotNull(change.RemovedExpiresAt);
        Assert.False(page.HasMore);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CompactRowMovedAboveFixedTarget_IsOmittedThenVisibleInNextCycle()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using TestFixture fixture = await TestFixture.CreateAsync(timeout.Token);
        Guid accountId = Guid.CreateVersion7();
        await fixture.InsertAccountAsync(accountId, "MovingCompactAccount", timeout.Token);
        Guid firstLibraryId = Id(31);
        Guid movingLibraryId = Id(32);
        await fixture.InsertLibraryAsync(firstLibraryId, accountId, "Stable row", timeout.Token);
        await fixture.InsertLibraryAsync(movingLibraryId, accountId, "Moving row", timeout.Token);
        await fixture.InsertMembershipAsync(firstLibraryId, accountId, "Viewer", 1, timeout.Token);
        await fixture.InsertMembershipAsync(movingLibraryId, accountId, "Editor", 2, timeout.Token);
        await fixture.InsertJournalAsync(accountId, firstLibraryId, "Upserted", 1, timeout.Token);
        await fixture.InsertJournalAsync(accountId, movingLibraryId, "Upserted", 2, timeout.Token);
        await fixture.SetCurrentVersionAsync(accountId, 2, timeout.Token);

        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullProjectionReader>();
        LibraryPullChangePage first = await reader.ReadChangesAsync(
            accountId,
            afterVersion: 0,
            targetVersion: 2,
            limit: 1,
            timeout.Token);
        Assert.Equal(1, Assert.Single(first.Items).Version);
        Assert.True(first.HasMore);

        await fixture.MoveCompactJournalRowAsync(
            accountId,
            movingLibraryId,
            version: 3,
            timeout.Token);
        LibraryPullChangePage remainder = await reader.ReadChangesAsync(
            accountId,
            afterVersion: 1,
            targetVersion: 2,
            limit: 10,
            timeout.Token);
        Assert.Empty(remainder.Items);
        Assert.False(remainder.HasMore);
        Assert.Null(remainder.LastVersion);

        LibraryPullChangePage nextCycle = await reader.ReadChangesAsync(
            accountId,
            afterVersion: 2,
            targetVersion: 3,
            limit: 10,
            timeout.Token);
        LibraryPullChange moved = Assert.Single(nextCycle.Items);
        Assert.Equal(movingLibraryId, moved.LibraryId);
        Assert.Equal(3, moved.Version);
        Assert.Equal(LibraryPullChangeKind.Upserted, moved.Kind);
    }

    private static Guid Id(int value) =>
        Guid.Parse($"00000000-0000-0000-0000-{value:D12}");

    private sealed class TestFixture : IAsyncDisposable
    {
        private readonly PostgreSqlContainer database;

        private TestFixture(PostgreSqlContainer database, ServiceProvider services)
        {
            this.database = database;
            Services = services;
        }

        internal ServiceProvider Services { get; }

        internal static async Task<TestFixture> CreateAsync(CancellationToken cancellationToken)
        {
            PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
                .WithDatabase("legivum")
                .WithUsername("legivum_test")
                .WithPassword(Guid.NewGuid().ToString("N"))
                .Build();
            await database.StartAsync(cancellationToken);
            ServiceProvider services = BuildServices(database.GetConnectionString());
            await MigrationRunner.RunAsync(services, cancellationToken);
            return new TestFixture(database, services);
        }

        internal Task InsertAccountAsync(
            Guid accountId,
            string username,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                INSERT INTO identity.accounts
                    (id, username, normalized_username, status, is_instance_admin,
                     security_stamp, created_at, updated_at)
                VALUES
                    (@id, @username, upper(@username), 'Active', false,
                     @security_stamp, NOW(), NOW());
                """,
                cancellationToken,
                ("id", accountId),
                ("username", username),
                ("security_stamp", Guid.NewGuid()));

        internal Task InsertLibraryAsync(
            Guid libraryId,
            Guid creatorAccountId,
            string name,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                INSERT INTO libraries.libraries
                    (id, name, description, is_visible_on_profile, created_by_account_id,
                     creation_request_id, created_at, updated_at)
                VALUES
                    (@id, @name, 'Fixture description', true, @account_id,
                     @request_id, NOW(), NOW());
                """,
                cancellationToken,
                ("id", libraryId),
                ("name", name),
                ("account_id", creatorAccountId),
                ("request_id", Guid.CreateVersion7()));

        internal Task InsertMembershipAsync(
            Guid libraryId,
            Guid accountId,
            string role,
            long syncVersion,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                INSERT INTO libraries.library_memberships
                    (library_id, account_id, role, joined_at, sync_version)
                VALUES
                    (@library_id, @account_id, @role, NOW(), @sync_version);
                """,
                cancellationToken,
                ("library_id", libraryId),
                ("account_id", accountId),
                ("role", role),
                ("sync_version", syncVersion));

        internal Task SetCurrentVersionAsync(
            Guid accountId,
            long version,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                INSERT INTO libraries.account_library_sync_states (account_id, current_version)
                VALUES (@account_id, @version)
                ON CONFLICT (account_id) DO UPDATE SET current_version = EXCLUDED.current_version;
                """,
                cancellationToken,
                ("account_id", accountId),
                ("version", version));

        internal Task InsertJournalAsync(
            Guid accountId,
            Guid libraryId,
            string state,
            long version,
            CancellationToken cancellationToken)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset? expiry = state == "Removed" ? now.AddDays(35) : null;
            return ExecuteAsync(
                """
                INSERT INTO libraries.library_change_journal
                    (account_id, library_id, state, version, occurred_at, removed_expires_at)
                VALUES
                    (@account_id, @library_id, @state, @version, @occurred_at, @removed_expires_at);
                """,
                cancellationToken,
                ("account_id", accountId),
                ("library_id", libraryId),
                ("state", state),
                ("version", version),
                ("occurred_at", now),
                ("removed_expires_at", expiry ?? (object)DBNull.Value));
        }

        internal Task MoveCompactJournalRowAsync(
            Guid accountId,
            Guid libraryId,
            long version,
            CancellationToken cancellationToken) =>
            ExecuteAsync(
                """
                UPDATE libraries.library_change_journal
                SET version = @version, occurred_at = NOW()
                WHERE account_id = @account_id AND library_id = @library_id;
                UPDATE libraries.library_memberships
                SET sync_version = @version
                WHERE account_id = @account_id AND library_id = @library_id;
                UPDATE libraries.account_library_sync_states
                SET current_version = @version
                WHERE account_id = @account_id;
                """,
                cancellationToken,
                ("account_id", accountId),
                ("library_id", libraryId),
                ("version", version));

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            await database.DisposeAsync();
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

        private async Task ExecuteAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object Value)[] parameters)
        {
            await using var connection = new NpgsqlConnection(database.GetConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach ((string name, object value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
