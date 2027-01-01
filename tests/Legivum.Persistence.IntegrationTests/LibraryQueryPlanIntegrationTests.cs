using System.Data.Common;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Infrastructure;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Listing;
using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Planning;
using Legivum.Modules.Reading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibraryQueryPlanIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MembershipScopedList_UsesCursorIndexWithoutSequentialScans()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid actorId = Guid.CreateVersion7();
        Guid otherId = Guid.CreateVersion7();
        await SeedAsync(
            connectionString,
            actorId,
            otherId,
            timeout.Token);
        var commandRecorder = new QueryCommandRecorder();
        await using LegivumDbContext context = CreateQueryContext(
            services,
            connectionString,
            commandRecorder);
        var service = new ListLibrariesService(context);
        LibraryListResponse response = await service.ListAsync(
            actorId,
            20,
            new LibraryCursor(
                new DateTimeOffset(2026, 8, 11, 11, 59, 55, TimeSpan.Zero),
                Guid.CreateVersion7()),
            timeout.Token);

        Assert.Equal(20, response.Items.Count);
        Assert.NotNull(response.NextCursor);
        string planJson = await ExplainAsync(
            connectionString,
            commandRecorder.SingleCommand,
            timeout.Token);
        using JsonDocument document = JsonDocument.Parse(planJson);
        JsonElement rootPlan = document.RootElement[0].GetProperty("Plan");
        JsonElement[] nodes = Traverse(rootPlan).ToArray();

        Assert.Contains(
            nodes,
            node => node.TryGetProperty("Index Name", out JsonElement indexName) &&
                indexName.GetString() == "ix_library_memberships_account_cursor");
        Assert.DoesNotContain(
            nodes,
            node => node.GetProperty("Node Type").GetString() == "Seq Scan" &&
                node.TryGetProperty("Relation Name", out JsonElement relation) &&
                relation.GetString() is "library_memberships" or "libraries");
        Assert.InRange(rootPlan.GetProperty("Actual Rows").GetDouble(), 1, 21);
        Assert.True(document.RootElement[0].GetProperty("Execution Time").GetDouble() >= 0);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BookList_UsesBoundedCommandsAndCopyCursorIndex()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        Guid actorId = Guid.CreateVersion7();
        Guid otherId = Guid.CreateVersion7();
        Guid libraryId = await SeedBookCopiesAsync(
            connectionString,
            actorId,
            otherId,
            timeout.Token);
        var commandRecorder = new MultipleQueryCommandRecorder();
        await using LegivumDbContext context = CreateQueryContext(
            services,
            connectionString,
            commandRecorder);
        var service = new ListLibraryBooksService(
            context,
            new CatalogBookProjectionReader(context),
            new LibraryBookLookReader(context));

        ListLibraryBooksResult result = await service.ListAsync(
            actorId,
            libraryId,
            20,
            null,
            BookListState.Active,
            categoryId: null,
            withoutCategory: false,
            timeout.Token);

        Assert.Equal(ListLibraryBooksStatus.Found, result.Status);
        Assert.Equal(20, result.Response!.Items.Count);
        Assert.NotNull(result.Response.NextCursor);
        // Copies, their catalog projection, and the chosen cover designs: one
        // bounded query each, whatever the page size.
        Assert.Equal(3, commandRecorder.Commands.Count);
        Assert.Single(
            commandRecorder.Commands,
            command => command.CommandText.Contains(
                "media.book_covers",
                StringComparison.Ordinal));
        CapturedCommand copyCommand = Assert.Single(
            commandRecorder.Commands,
            command => command.CommandText.Contains(
                "libraries.copies",
                StringComparison.Ordinal));
        CapturedCommand catalogCommand = Assert.Single(
            commandRecorder.Commands,
            command => command.CommandText.Contains(
                "catalog.library_editions",
                StringComparison.Ordinal));
        Guid[] catalogIds = Assert.IsType<Guid[]>(
            Assert.Single(catalogCommand.Parameters).Value);
        Assert.InRange(catalogIds.Length, 1, 50);

        string planJson = await ExplainAsync(
            connectionString,
            copyCommand,
            timeout.Token);
        using JsonDocument document = JsonDocument.Parse(planJson);
        JsonElement rootPlan = document.RootElement[0].GetProperty("Plan");
        JsonElement[] nodes = Traverse(rootPlan).ToArray();
        Assert.Contains(
            nodes,
            node => node.TryGetProperty("Index Name", out JsonElement indexName) &&
                indexName.GetString() == "ix_copies_library_created_id_desc");
        Assert.DoesNotContain(
            nodes,
            node => node.GetProperty("Node Type").GetString() == "Seq Scan" &&
                node.TryGetProperty("Relation Name", out JsonElement relation) &&
                relation.GetString() == "copies");
        Assert.InRange(rootPlan.GetProperty("Actual Rows").GetDouble(), 1, 21);
    }

    private static LegivumDbContext CreateQueryContext(
        ServiceProvider services,
        string connectionString,
        DbCommandInterceptor commandRecorder)
    {
        var options = new DbContextOptionsBuilder<LegivumDbContext>();
        PersistenceOptions.Configure(options, connectionString);
        options.AddInterceptors(commandRecorder);
        return new LegivumDbContext(
            options.Options,
            services.GetServices<ILegivumModelConfiguration>());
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

    private static async Task SeedAsync(
        string connectionString,
        Guid actorId,
        Guid otherId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@actor_id, 'PlanActor', 'PLANACTOR', 'Active', FALSE,
                 gen_random_uuid(), NOW(), NOW()),
                (@other_id, 'PlanOther', 'PLANOTHER', 'Active', FALSE,
                 gen_random_uuid(), NOW(), NOW());

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            SELECT
                md5('library-' || value)::uuid,
                'Library ' || value,
                CASE WHEN value <= 10000 THEN @actor_id ELSE @other_id END,
                md5('request-' || value)::uuid,
                TIMESTAMPTZ '2026-08-11 12:00:00+00' - value * INTERVAL '1 millisecond',
                TIMESTAMPTZ '2026-08-11 12:00:00+00' - value * INTERVAL '1 millisecond'
            FROM generate_series(1, 20000) AS value;

            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            SELECT id, created_by_account_id, 'Owner', created_at
            FROM libraries.libraries;

            ANALYZE libraries.libraries;
            ANALYZE libraries.library_memberships;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = 90,
        };
        command.Parameters.AddWithValue("actor_id", actorId);
        command.Parameters.AddWithValue("other_id", otherId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<Guid> SeedBookCopiesAsync(
        string connectionString,
        Guid actorId,
        Guid otherId,
        CancellationToken cancellationToken)
    {
        Guid libraryId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        Guid otherLibraryId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@actor_id, 'BookPlanActor', 'BOOKPLANACTOR', 'Active', FALSE,
                 gen_random_uuid(), NOW(), NOW()),
                (@other_id, 'BookPlanOther', 'BOOKPLANOTHER', 'Active', FALSE,
                 gen_random_uuid(), NOW(), NOW());

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            VALUES
                (@library_id, 'Book Plan Target', @actor_id,
                 '20000000-0000-0000-0000-000000000001', NOW(), NOW()),
                (@other_library_id, 'Book Plan Other', @other_id,
                 '20000000-0000-0000-0000-000000000002', NOW(), NOW());

            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES
                (@library_id, @actor_id, 'Owner', NOW()),
                (@other_library_id, @other_id, 'Owner', NOW());

            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            VALUES
                ('30000000-0000-0000-0000-000000000001', 'Library',
                 @library_id, @library_id, 'Manual', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000002', 'Library',
                 @other_library_id, @other_library_id, 'Manual', NOW(), NOW());

            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, format, created_at, updated_at)
            VALUES
                ('40000000-0000-0000-0000-000000000001',
                 '30000000-0000-0000-0000-000000000001', 'Library',
                 @library_id, @library_id, 'Manual', 'Target Book', 'Print', NOW(), NOW()),
                ('40000000-0000-0000-0000-000000000002',
                 '30000000-0000-0000-0000-000000000002', 'Library',
                 @other_library_id, @other_library_id, 'Manual', 'Other Book', 'Print', NOW(), NOW());

            INSERT INTO catalog.library_editions
                (id, library_id, edition_id, edition_scope_key, edition_format, created_at)
            VALUES
                ('50000000-0000-0000-0000-000000000001', @library_id,
                 '40000000-0000-0000-0000-000000000001', @library_id, 'Print', NOW()),
                ('50000000-0000-0000-0000-000000000002', @other_library_id,
                 '40000000-0000-0000-0000-000000000002', @other_library_id, 'Print', NOW());

            INSERT INTO libraries.copies
                (id, library_id, catalog_entry_id, catalog_format,
                 created_by_account_id, creation_request_id, request_fingerprint,
                 medium, created_at, updated_at)
            SELECT
                md5('target-copy-' || value)::uuid,
                @library_id,
                '50000000-0000-0000-0000-000000000001',
                'Print',
                @actor_id,
                md5('target-request-' || value)::uuid,
                decode(md5('target-fingerprint-' || value) || md5('target-fingerprint-2-' || value), 'hex'),
                'Physical',
                TIMESTAMPTZ '2026-08-13 12:00:00+00' - value * INTERVAL '1 millisecond',
                TIMESTAMPTZ '2026-08-13 12:00:00+00' - value * INTERVAL '1 millisecond'
            FROM generate_series(1, 10000) AS value;

            INSERT INTO libraries.copies
                (id, library_id, catalog_entry_id, catalog_format,
                 created_by_account_id, creation_request_id, request_fingerprint,
                 medium, created_at, updated_at)
            SELECT
                md5('other-copy-' || value)::uuid,
                @other_library_id,
                '50000000-0000-0000-0000-000000000002',
                'Print',
                @other_id,
                md5('other-request-' || value)::uuid,
                decode(md5('other-fingerprint-' || value) || md5('other-fingerprint-2-' || value), 'hex'),
                'Physical',
                TIMESTAMPTZ '2026-08-13 12:00:00+00' - value * INTERVAL '1 millisecond',
                TIMESTAMPTZ '2026-08-13 12:00:00+00' - value * INTERVAL '1 millisecond'
            FROM generate_series(1, 10000) AS value;

            ANALYZE libraries.copies;
            ANALYZE libraries.library_memberships;
            ANALYZE catalog.library_editions;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = 90,
        };
        command.Parameters.AddWithValue("actor_id", actorId);
        command.Parameters.AddWithValue("other_id", otherId);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("other_library_id", otherLibraryId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return libraryId;
    }

    private static async Task<string> ExplainAsync(
        string connectionString,
        CapturedCommand capturedCommand,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)\n{capturedCommand.CommandText}",
            connection);
        foreach (CapturedParameter parameter in capturedCommand.Parameters)
        {
            command.Parameters.Add(new NpgsqlParameter
            {
                ParameterName = parameter.Name,
                NpgsqlDbType = parameter.Type,
                Value = parameter.Value,
            });
        }

        return Assert.IsType<string>(
            await command.ExecuteScalarAsync(cancellationToken));
    }

    private static IEnumerable<JsonElement> Traverse(JsonElement node)
    {
        yield return node;
        if (!node.TryGetProperty("Plans", out JsonElement plans))
        {
            yield break;
        }

        foreach (JsonElement child in plans.EnumerateArray())
        {
            foreach (JsonElement descendant in Traverse(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class QueryCommandRecorder : DbCommandInterceptor
    {
        private CapturedCommand? capturedCommand;

        internal CapturedCommand SingleCommand =>
            Assert.IsType<CapturedCommand>(capturedCommand);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Assert.Null(capturedCommand);
            capturedCommand = new CapturedCommand(
                command.CommandText,
                [
                    .. command.Parameters
                        .Cast<NpgsqlParameter>()
                        .Select(parameter => new CapturedParameter(
                            parameter.ParameterName,
                            parameter.NpgsqlDbType,
                            parameter.Value ?? DBNull.Value)),
                ]);
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }
    }

    private sealed class MultipleQueryCommandRecorder : DbCommandInterceptor
    {
        internal List<CapturedCommand> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(new CapturedCommand(
                command.CommandText,
                [
                    .. command.Parameters
                        .Cast<NpgsqlParameter>()
                        .Select(parameter => new CapturedParameter(
                            parameter.ParameterName,
                            parameter.NpgsqlDbType,
                            parameter.Value ?? DBNull.Value)),
                ]));
            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }
    }

    private sealed record CapturedCommand(
        string CommandText,
        IReadOnlyList<CapturedParameter> Parameters);

    private sealed record CapturedParameter(
        string Name,
        NpgsqlDbType Type,
        object Value);
}
