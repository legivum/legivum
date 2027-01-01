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

public abstract class LibrarySyncIntegrationTest : IAsyncLifetime
{
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
    private readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:18.4-alpine")
        .WithDatabase("legivum")
        .WithUsername("legivum_test")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();
    private ServiceProvider? services;

    protected CancellationToken CancellationToken => timeout.Token;
    protected IServiceProvider Services => services ?? throw new InvalidOperationException("The fixture has not started.");

    public async ValueTask InitializeAsync()
    {
        await database.StartAsync(CancellationToken);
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
        await MigrationRunner.RunAsync(services, CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (services is not null) await services.DisposeAsync();
        await database.DisposeAsync();
        timeout.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task<Guid> SeedAccountAsync(Guid? requested = null)
    {
        Guid account = requested ?? Guid.CreateVersion7();
        await ExecuteSqlAsync("""
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin, security_stamp, created_at, updated_at)
            VALUES (@account, @username, upper(@username), 'Active', FALSE, @stamp, now(), now());
            """, ("account", account), ("username", "SyncFixture" + account.ToString("N")), ("stamp", Guid.NewGuid()));
        return account;
    }

    protected async Task<Guid> SeedLibraryAsync(Guid account, bool membership = true)
    {
        Guid library = Guid.CreateVersion7();
        await ExecuteSqlAsync("""
            INSERT INTO libraries.libraries (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@library, 'Private sync fixture', @account, @request, now(), now());
            """, ("account", account), ("library", library), ("request", Guid.CreateVersion7()));
        if (membership) await ExecuteSqlAsync("""
            INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at)
            VALUES (@account, @library, 'Editor', now());
            """, ("account", account), ("library", library));
        return library;
    }

    protected async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync(CancellationToken);
        return connection;
    }

    protected async Task ExecuteSqlAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await OpenConnectionAsync();
        await using NpgsqlCommand command = CreateCommand(connection, sql, parameters);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }

    protected async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await OpenConnectionAsync();
        await using NpgsqlCommand command = CreateCommand(connection, sql, parameters);
        return (T)(await command.ExecuteScalarAsync(CancellationToken)
            ?? throw new InvalidOperationException("The fixture query returned no value."));
    }

    protected static NpgsqlCommand CreateCommand(NpgsqlConnection connection, string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }
}
