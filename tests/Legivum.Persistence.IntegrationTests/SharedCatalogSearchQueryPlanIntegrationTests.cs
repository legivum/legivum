using System.Data.Common;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Infrastructure;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Intake;
using Legivum.Modules.Libraries;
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

public sealed class SharedCatalogSearchQueryPlanIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Theory]
    [InlineData("Shared 09999", "ix_editions_shared_search_title")]
    [InlineData("9780000099990", "ix_edition_identifiers_shared_value")]
    [Trait("Category", "Integration")]
    public async Task Search_UsesSharedLookupIndexWithBoundedCommands(
        string queryValue,
        string expectedIndex)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using PostgreSqlContainer container = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await container.StartAsync(timeout.Token);
        string connectionString = container.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);
        await SeedAsync(connectionString, timeout.Token);

        var recorder = new MultipleQueryCommandRecorder();
        await using LegivumDbContext context = CreateQueryContext(
            services,
            connectionString,
            recorder);
        var reader = new SharedCatalogEditionSearchReader(context);
        IReadOnlyList<SharedCatalogEditionSearchItem> result = await reader.SearchAsync(
            SharedCatalogEditionSearchQuery.Create(queryValue, 10),
            timeout.Token);

        Assert.InRange(result.Count, 1, 10);
        Assert.All(result, item =>
        {
            Assert.StartsWith("Shared", item.Title, StringComparison.Ordinal);
            Assert.DoesNotContain("LOCAL_CATALOG_CANARY", item.Title, StringComparison.Ordinal);
        });
        Assert.InRange(recorder.Commands.Count, 1, 3);
        CapturedCommand candidateCommand = recorder.Commands[0];
        Assert.Contains("LIMIT", candidateCommand.CommandText, StringComparison.OrdinalIgnoreCase);
        string planJson = await ExplainAsync(
            connectionString,
            candidateCommand,
            timeout.Token);
        using JsonDocument document = JsonDocument.Parse(planJson);
        JsonElement[] nodes = Traverse(document.RootElement[0].GetProperty("Plan")).ToArray();
        Assert.Contains(
            nodes,
            node => node.TryGetProperty("Index Name", out JsonElement indexName) &&
                indexName.GetString() == expectedIndex);
        Assert.DoesNotContain(
            nodes,
            node => node.GetProperty("Node Type").GetString() == "Seq Scan" &&
                node.TryGetProperty("Relation Name", out JsonElement relation) &&
                relation.GetString() == (expectedIndex.Contains(
                    "identifiers",
                    StringComparison.Ordinal)
                        ? "edition_identifiers"
                        : "editions"));
    }

    private static ServiceProvider BuildServices(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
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

    private static LegivumDbContext CreateQueryContext(
        ServiceProvider services,
        string connectionString,
        DbCommandInterceptor recorder)
    {
        var options = new DbContextOptionsBuilder<LegivumDbContext>();
        PersistenceOptions.Configure(options, connectionString);
        options.AddInterceptors(recorder);
        return new LegivumDbContext(
            options.Options,
            services.GetServices<ILegivumModelConfiguration>());
    }

    private static async Task SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                ('81000000-0000-0000-0000-000000000003', 'SearchPlan',
                 'SEARCHPLAN', 'Active', FALSE, gen_random_uuid(), NOW(), NOW());

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            VALUES
                ('81000000-0000-0000-0000-000000000001', 'Plan Library',
                 '81000000-0000-0000-0000-000000000003',
                 '81000000-0000-0000-0000-000000000002', NOW(), NOW());

            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            SELECT
                md5('shared-work-' || value)::uuid, 'Shared', NULL::uuid,
                '00000000-0000-0000-0000-000000000000'::uuid, 'Manual', NOW(), NOW()
            FROM generate_series(1, 10000) value
            ;

            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            SELECT
                md5('local-work-' || value)::uuid, 'Library',
                '81000000-0000-0000-0000-000000000001'::uuid,
                '81000000-0000-0000-0000-000000000001'::uuid, 'Manual', NOW(), NOW()
            FROM generate_series(1, 10000) value;

            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, format, created_at, updated_at)
            SELECT
                md5('shared-edition-' || value)::uuid,
                md5('shared-work-' || value)::uuid, 'Shared', NULL,
                '00000000-0000-0000-0000-000000000000', 'Manual',
                'Shared ' || lpad(value::text, 5, '0'), 'Print', NOW(), NOW()
            FROM generate_series(1, 10000) value
            ;

            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, format, created_at, updated_at)
            SELECT
                md5('local-edition-' || value)::uuid,
                md5('local-work-' || value)::uuid, 'Library',
                '81000000-0000-0000-0000-000000000001',
                '81000000-0000-0000-0000-000000000001', 'Manual',
                'LOCAL_CATALOG_CANARY ' || lpad(value::text, 5, '0'),
                'Print', NOW(), NOW()
            FROM generate_series(1, 10000) value;

            INSERT INTO catalog.edition_identifiers (edition_id, scope_key, type, value)
            SELECT
                md5('shared-edition-' || value)::uuid,
                '00000000-0000-0000-0000-000000000000', 'Isbn13',
                candidate || ((10 - (
                    substring(candidate, 1, 1)::integer +
                    substring(candidate, 2, 1)::integer * 3 +
                    substring(candidate, 3, 1)::integer +
                    substring(candidate, 4, 1)::integer * 3 +
                    substring(candidate, 5, 1)::integer +
                    substring(candidate, 6, 1)::integer * 3 +
                    substring(candidate, 7, 1)::integer +
                    substring(candidate, 8, 1)::integer * 3 +
                    substring(candidate, 9, 1)::integer +
                    substring(candidate, 10, 1)::integer * 3 +
                    substring(candidate, 11, 1)::integer +
                    substring(candidate, 12, 1)::integer * 3) % 10) % 10)::text
            FROM (
                SELECT value, '97800000' || lpad(value::text, 4, '0') AS candidate
                FROM generate_series(1, 10000) value
            ) isbn_seed;

            ANALYZE catalog.editions;
            ANALYZE catalog.edition_identifiers;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = 120,
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string> ExplainAsync(
        string connectionString,
        CapturedCommand captured,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)\n{captured.CommandText}",
            connection);
        foreach (CapturedParameter parameter in captured.Parameters)
        {
            command.Parameters.Add(new NpgsqlParameter
            {
                ParameterName = parameter.Name,
                NpgsqlDbType = parameter.Type,
                Value = parameter.Value,
            });
        }
        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static IEnumerable<JsonElement> Traverse(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("Plans", out JsonElement plans))
        {
            foreach (JsonElement child in plans.EnumerateArray())
            {
                foreach (JsonElement descendant in Traverse(child))
                {
                    yield return descendant;
                }
            }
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
                [.. command.Parameters.Cast<NpgsqlParameter>().Select(parameter =>
                    new CapturedParameter(
                        parameter.ParameterName,
                        parameter.NpgsqlDbType,
                        parameter.Value ?? DBNull.Value))]));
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
