using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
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

public sealed partial class LibraryMembershipJournalIntegrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20260928133436_PrivateBookCovers";
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
    private readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:18.4-alpine")
        .WithDatabase("legivum")
        .WithUsername("legivum_test")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();
    private ServiceProvider services = null!;

    public async ValueTask InitializeAsync()
    {
        await database.StartAsync(timeout.Token);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = database.GetConnectionString(),
        }).Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddLegivumPersistence(configuration);
        collection.AddIdentityAccessModule();
        collection.AddCatalogModule();
        collection.AddLibrariesModule();
        collection.AddReadingModule();
        collection.AddPlanningModule();
        collection.AddIntakePersistence();
        collection.AddSyncModule();
        collection.AddMediaModule();
        services = collection.BuildServiceProvider();
        await MigrationRunner.RunAsync(services, timeout.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        await database.DisposeAsync();
        timeout.Dispose();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RawMembershipChanges_RecordCompactJournalAndPreserveSemanticNoOps()
    {
        (Guid account, Guid library) = await SeedAsync();
        await AssertStateAsync(account, library, 1, "Upserted");
        await ExecuteAsync("""
            UPDATE libraries.library_memberships SET role = 'Editor' WHERE account_id = @account;
            INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at)
            VALUES (@account, @library, 'Editor', now()) ON CONFLICT DO NOTHING;
            INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at)
            VALUES (@account, @library, 'Editor', now())
            ON CONFLICT (library_id, account_id) DO UPDATE SET role = EXCLUDED.role;
            """, ("account", account), ("library", library));
        await AssertStateAsync(account, library, 1, "Upserted");
        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer' WHERE account_id = @account", ("account", account));
        await AssertStateAsync(account, library, 2, "Upserted");
        await ExecuteAsync("DELETE FROM libraries.library_memberships WHERE account_id = @account", ("account", account));
        await AssertStateAsync(account, library, 3, "Removed");
        await InsertMembershipAsync(account, library);
        await AssertStateAsync(account, library, 4, "Upserted");
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
    }

    private async Task<(Guid Account, Guid Library)> SeedAsync(bool membership = true)
    {
        Guid account = Guid.CreateVersion7();
        Guid library = Guid.CreateVersion7();
        await ExecuteAsync("""
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin, security_stamp, created_at, updated_at)
            VALUES (@account, @username, upper(@username), 'Active', FALSE, @stamp, now(), now());
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@library, 'Private fixture', @account, @request, now(), now());
            """, ("account", account), ("library", library), ("username", "Fixture" + account.ToString("N")),
            ("stamp", Guid.NewGuid()), ("request", Guid.NewGuid()));
        if (membership) await InsertMembershipAsync(account, library);
        return (account, library);
    }

    private Task InsertMembershipAsync(Guid account, Guid library) => ExecuteAsync("""
        INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at)
        VALUES (@account, @library, 'Editor', now());
        """, ("account", account), ("library", library));

    private async Task AssertStateAsync(Guid account, Guid library, long version, string state)
    {
        Assert.Equal(version, await ScalarAsync<long>("SELECT current_version FROM libraries.account_library_sync_states WHERE account_id = @account", ("account", account)));
        Assert.Equal(version, await ScalarAsync<long>("SELECT version FROM libraries.library_change_journal WHERE account_id = @account AND library_id = @library", ("account", account), ("library", library)));
        Assert.Equal(state, await ScalarAsync<string>("SELECT state FROM libraries.library_change_journal WHERE account_id = @account AND library_id = @library", ("account", account), ("library", library)));
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand command = CreateCommand(connection, sql, parameters);
        await command.ExecuteNonQueryAsync(timeout.Token);
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand command = CreateCommand(connection, sql, parameters);
        return (T)(await command.ExecuteScalarAsync(timeout.Token) ?? throw new InvalidOperationException("Expected a fixture query result."));
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync(timeout.Token);
        return connection;
    }

    private static NpgsqlCommand CreateCommand(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }
}
