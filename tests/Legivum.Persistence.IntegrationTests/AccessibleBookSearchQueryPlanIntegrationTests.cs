using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Features.Search;
using Legivum.Modules.Reading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class AccessibleBookSearchQueryPlanIntegrationTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private static readonly Guid AccountId = Guid.Parse("85000000-0000-0000-0000-000000000001");
    private static readonly Guid LibraryId = Guid.Parse("85000000-0000-0000-0000-000000000002");

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ProductionSearch_UsesTrigramIndexAndReturnsABoundedAuthorizedPage()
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

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        AccessibleBookSearchService search = scope.ServiceProvider
            .GetRequiredService<AccessibleBookSearchService>();
        Assert.True(BookSearchQuery.TryCreate(
            "needle 09999",
            null,
            null,
            null,
            null,
            10,
            null,
            out BookSearchQuery? query,
            out _));
        var response = await search.SearchAsync(AccountId, query!, timeout.Token);
        Assert.Single(response.Items);
        Assert.Contains("Needle 09999", response.Items[0].Title, StringComparison.Ordinal);
        Assert.Null(response.NextCursor);

        string planJson = await ExplainAsync(connectionString, query!, timeout.Token);
        using JsonDocument plan = JsonDocument.Parse(planJson);
        JsonElement[] nodes = Traverse(plan.RootElement[0].GetProperty("Plan")).ToArray();
        Assert.Contains(nodes, node =>
            node.TryGetProperty("Index Name", out JsonElement index) &&
            index.GetString() == "ix_editions_search_title_trgm");
        Assert.DoesNotContain(nodes, node =>
            node.GetProperty("Node Type").GetString() == "Seq Scan" &&
            node.TryGetProperty("Relation Name", out JsonElement relation) &&
            relation.GetString() == "editions");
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
        services.AddSyncModule();
        return services.BuildServiceProvider();
    }

    private static async Task SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES (@account, 'PlanSearcher', 'PLANSEARCHER', 'Active', FALSE,
                    gen_random_uuid(), NOW(), NOW());
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES (@library, 'Search Plan Library', @account, gen_random_uuid(), NOW(), NOW());
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library, @account, 'Owner', NOW());

            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            SELECT md5('search-work-' || value)::uuid, 'Library', @library, @library,
                   'Manual', NOW(), NOW()
            FROM generate_series(1, 10000) value;
            INSERT INTO catalog.work_titles
                (id, work_id, scope_key, kind, value, position)
            SELECT md5('search-title-' || value)::uuid,
                   md5('search-work-' || value)::uuid, @library, 'Preferred',
                   'Inventory work ' || lpad(value::text, 5, '0'), 0
            FROM generate_series(1, 10000) value;
            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, format, created_at, updated_at)
            SELECT md5('search-edition-' || value)::uuid,
                   md5('search-work-' || value)::uuid, 'Library', @library, @library,
                   'Manual',
                   CASE WHEN value = 9999 THEN 'The Needle 09999 Volume'
                        ELSE 'Inventory book ' || lpad(value::text, 5, '0') END,
                   'Print', NOW(), NOW()
            FROM generate_series(1, 10000) value;
            INSERT INTO catalog.library_editions
                (id, library_id, edition_id, edition_scope_key, edition_format,
                 revision, created_at)
            SELECT md5('search-binding-' || value)::uuid, @library,
                   md5('search-edition-' || value)::uuid, @library, 'Print', 1, NOW()
            FROM generate_series(1, 10000) value;
            INSERT INTO libraries.copies
                (id, library_id, catalog_entry_id, catalog_format,
                 created_by_account_id, creation_request_id, request_fingerprint,
                 medium, state, revision, created_at, updated_at)
            SELECT md5('search-copy-' || value)::uuid, @library,
                   md5('search-binding-' || value)::uuid, 'Print', @account,
                   md5('search-request-' || value)::uuid,
                   decode(repeat('00', 32), 'hex'), 'Physical', 'Active', 1,
                   NOW() - make_interval(secs => value),
                   NOW() - make_interval(secs => value)
            FROM generate_series(1, 10000) value;
            ANALYZE catalog.editions;
            ANALYZE catalog.work_titles;
            ANALYZE catalog.library_editions;
            ANALYZE libraries.copies;
            ANALYZE libraries.library_memberships;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 120 };
        command.Parameters.AddWithValue("account", AccountId);
        command.Parameters.AddWithValue("library", LibraryId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string> ExplainAsync(
        string connectionString,
        BookSearchQuery query,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)\n{AccessibleBookSearchService.SearchSql}",
            connection)
        {
            CommandTimeout = 120,
        };
        Add(command, "account_id", AccountId, NpgsqlDbType.Uuid);
        Add(command, "copy_state", "Active", NpgsqlDbType.Text);
        Add(command, "library_id", null, NpgsqlDbType.Uuid);
        Add(command, "location_id", null, NpgsqlDbType.Uuid);
        Add(command, "reading_status", null, NpgsqlDbType.Text);
        Add(command, "cursor_at", null, NpgsqlDbType.TimestampTz);
        Add(command, "cursor_id", null, NpgsqlDbType.Uuid);
        Add(command, "isbn", query.Isbn, NpgsqlDbType.Text);
        Add(command, "pattern", query.Pattern, NpgsqlDbType.Text);
        Add(command, "take", query.Limit + 1, NpgsqlDbType.Integer);
        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static void Add(NpgsqlCommand command, string name, object? value, NpgsqlDbType type) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value ?? DBNull.Value });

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
}
