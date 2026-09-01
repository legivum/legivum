using System.Diagnostics;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Reading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class LibraryPullQueryPlanIntegrationTests(ITestOutputHelper output)
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private const int DatasetSize = 10_000;
    private const int BaselinePageSize = 100;
    private const int FeedPageSize = 500;
    private const int CleanupBatchSize = 500;
    private const int MeasurementSamples = 9;
    private static readonly Guid AccountId =
        Guid.Parse("86000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset CleanupNow =
        new(2030, 4, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PullQueries_UseBoundedIndexBackedPlansAtTenThousandRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using PostgreSqlContainer database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        string connectionString = database.GetConnectionString();
        await using ServiceProvider services = BuildServices(connectionString);
        await MigrationRunner.RunAsync(services, timeout.Token);

        var seedTimer = Stopwatch.StartNew();
        await SeedAsync(connectionString, timeout.Token);
        seedTimer.Stop();

        string postgreSqlVersion = await ReadPostgreSqlVersionAsync(
            connectionString,
            timeout.Token);
        Guid deepCursor = await ReadDeepBaselineCursorAsync(
            connectionString,
            timeout.Token);
        PlanEvidence firstBaseline = await ExplainBaselineAsync(
            connectionString,
            Guid.Empty,
            timeout.Token);
        BenchmarkEvidence baseline = await MeasureAsync(
            () => ExplainBaselineAsync(connectionString, deepCursor, timeout.Token));
        BenchmarkEvidence feed = await MeasureAsync(
            () => ExplainFeedAsync(connectionString, timeout.Token));
        BenchmarkEvidence cleanup = await MeasureAsync(
            () => ExplainCleanupAsync(connectionString, timeout.Token));

        WriteEvidence("baseline-first", postgreSqlVersion, firstBaseline, benchmark: null);
        WriteEvidence("baseline-deep", postgreSqlVersion, baseline.Plan, baseline);
        WriteEvidence("feed", postgreSqlVersion, feed.Plan, feed);
        WriteEvidence("cleanup", postgreSqlVersion, cleanup.Plan, cleanup);

        Assert.Equal(BaselinePageSize + 1, firstBaseline.ActualRows);
        Assert.Equal(BaselinePageSize + 1, baseline.Plan.ActualRows);
        Assert.Equal(FeedPageSize + 1, feed.Plan.ActualRows);
        Assert.Equal(1, cleanup.Plan.ActualRows);
        AssertBoundedIndexPlan(
            firstBaseline,
            "pk_library_memberships",
            ["library_memberships", "libraries"],
            BaselinePageSize + 1,
            allowBoundedSort: true);
        AssertBoundedIndexPlan(
            baseline.Plan,
            "pk_library_memberships",
            ["library_memberships", "libraries"],
            BaselinePageSize + 1,
            allowBoundedSort: true);
        AssertBoundedIndexPlan(
            feed.Plan,
            "ix_library_change_journal_account_version",
            ["library_change_journal", "library_memberships", "libraries"],
            FeedPageSize + 1,
            allowBoundedSort: false);
        AssertBoundedIndexPlan(
            cleanup.Plan,
            "ix_library_change_journal_removed_expiry",
            ["library_change_journal"],
            CleanupBatchSize + 32,
            allowBoundedSort: true);
        Assert.Contains(
            cleanup.Plan.Nodes,
            node => node.GetProperty("Node Type").GetString() == "Tid Scan" &&
                RelationName(node) == "library_change_journal" &&
                WorkRows(node) == CleanupBatchSize);

        Assert.InRange(seedTimer.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(60));
        Assert.InRange(baseline.P95Milliseconds, 0, 1_000);
        Assert.InRange(feed.P95Milliseconds, 0, 1_000);
        Assert.InRange(cleanup.P95Milliseconds, 0, 1_000);
    }

    private static void AssertBoundedIndexPlan(
        PlanEvidence evidence,
        string requiredIndex,
        string[] protectedRelations,
        int maximumWorkRows,
        bool allowBoundedSort)
    {
        Assert.InRange(evidence.ExecutionMilliseconds, 0, 1_000);
        Assert.Contains(
            evidence.Nodes,
            node => node.TryGetProperty("Index Name", out JsonElement indexName) &&
                indexName.GetString() == requiredIndex);
        if (!allowBoundedSort)
        {
            Assert.DoesNotContain(
                evidence.Nodes,
                node => node.GetProperty("Node Type").GetString() is "Sort" or "Incremental Sort");
        }

        Assert.DoesNotContain(
            evidence.Nodes,
            node => node.GetProperty("Node Type").GetString() == "Seq Scan" &&
                node.TryGetProperty("Relation Name", out JsonElement relation) &&
                protectedRelations.Contains(relation.GetString()!));
        Assert.All(
            evidence.Nodes.Where(node =>
                protectedRelations.Contains(RelationName(node))),
            node => Assert.InRange(
                WorkRows(node),
                0,
                maximumWorkRows));
        Assert.All(
            evidence.Nodes.Where(node =>
                node.GetProperty("Node Type").GetString() is "Sort" or "Incremental Sort"),
            node => Assert.InRange(WorkRows(node), 0, maximumWorkRows));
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
            VALUES
                (@account_id, 'PullPlanAccount', 'PULLPLANACCOUNT', 'Active', FALSE,
                 gen_random_uuid(), NOW(), NOW());

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            SELECT
                md5('pull-plan-current-library-' || value)::uuid,
                'Pull plan library ' || value,
                @account_id,
                md5('pull-plan-current-request-' || value)::uuid,
                NOW() - value * INTERVAL '1 millisecond',
                NOW() - value * INTERVAL '1 millisecond'
            FROM generate_series(1, @dataset_size) AS value;

            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at, sync_version)
            SELECT
                id,
                @account_id,
                'Owner',
                created_at,
                row_number() OVER (ORDER BY id)
            FROM libraries.libraries;

            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            SELECT
                @account_id,
                library_id,
                'Upserted',
                sync_version,
                joined_at,
                NULL
            FROM libraries.library_memberships;

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            SELECT
                md5('pull-plan-cleanup-library-' || value)::uuid,
                'Expired cleanup library ' || value,
                @account_id,
                md5('pull-plan-cleanup-request-' || value)::uuid,
                @cleanup_now - INTERVAL '36 days',
                @cleanup_now - INTERVAL '36 days'
            FROM generate_series(1, @dataset_size) AS value;

            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            SELECT
                @account_id,
                id,
                'Removed',
                @dataset_size + row_number() OVER (ORDER BY id),
                @cleanup_now - INTERVAL '36 days',
                @cleanup_now - value * INTERVAL '1 millisecond'
            FROM (
                SELECT id, row_number() OVER (ORDER BY id) AS value
                FROM libraries.libraries
                WHERE name LIKE 'Expired cleanup library %'
            ) AS cleanup_libraries;

            INSERT INTO libraries.account_library_sync_states (account_id, current_version)
            VALUES (@account_id, @dataset_size * 2);

            ANALYZE libraries.libraries;
            ANALYZE libraries.library_memberships;
            ANALYZE libraries.library_change_journal;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = 90,
        };
        command.Parameters.AddWithValue("account_id", AccountId);
        command.Parameters.AddWithValue("dataset_size", DatasetSize);
        command.Parameters.AddWithValue("cleanup_now", CleanupNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static Task<PlanEvidence> ExplainBaselineAsync(
        string connectionString,
        Guid afterLibraryId,
        CancellationToken cancellationToken) =>
        ExplainAsync(
            connectionString,
            """
            SELECT
                library.id,
                library.name,
                library.description,
                library.is_visible_on_profile,
                membership_page.role,
                library.created_at,
                membership_page.joined_at,
                membership_page.sync_version
            FROM (
                SELECT library_id, role, joined_at, sync_version
                FROM libraries.library_memberships
                WHERE account_id = @account_id
                  AND sync_version <= @anchor_version
                  AND library_id > @after_library_id
                ORDER BY library_id
                LIMIT @take
            ) AS membership_page
            CROSS JOIN LATERAL (
                SELECT candidate.*
                FROM libraries.libraries AS candidate
                WHERE candidate.id = membership_page.library_id
                LIMIT 1
            ) AS library
            ORDER BY membership_page.library_id;
            """,
            [
                Parameter("account_id", NpgsqlDbType.Uuid, AccountId),
                Parameter("anchor_version", NpgsqlDbType.Bigint, DatasetSize),
                Parameter("after_library_id", NpgsqlDbType.Uuid, afterLibraryId),
                Parameter("take", NpgsqlDbType.Integer, BaselinePageSize + 1),
            ],
            cancellationToken);

    private static Task<PlanEvidence> ExplainFeedAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        ExplainAsync(
            connectionString,
            """
            SELECT
                journal.library_id,
                journal.version,
                journal.state,
                journal.occurred_at,
                journal.removed_expires_at,
                library.id,
                library.name,
                library.description,
                library.is_visible_on_profile,
                membership.role,
                library.created_at,
                membership.joined_at,
                membership.sync_version
            FROM libraries.library_change_journal AS journal
            LEFT JOIN libraries.library_memberships AS membership
                ON membership.account_id = @account_id
               AND membership.account_id = journal.account_id
               AND membership.library_id = journal.library_id
            LEFT JOIN libraries.libraries AS library
                ON library.id = journal.library_id
            WHERE journal.account_id = @account_id
              AND journal.version > @after_version
              AND journal.version <= @target_version
            ORDER BY journal.version, journal.library_id
            LIMIT @take;
            """,
            [
                Parameter("account_id", NpgsqlDbType.Uuid, AccountId),
                Parameter("after_version", NpgsqlDbType.Bigint, DatasetSize / 2),
                Parameter("target_version", NpgsqlDbType.Bigint, DatasetSize),
                Parameter("take", NpgsqlDbType.Integer, FeedPageSize + 1),
            ],
            cancellationToken);

    private static Task<PlanEvidence> ExplainCleanupAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        ExplainAsync(
            connectionString,
            """
            WITH expired AS (
                SELECT ctid
                FROM libraries.library_change_journal
                WHERE state = 'Removed'
                  AND removed_expires_at <= @now
                ORDER BY removed_expires_at, account_id, library_id
                FOR UPDATE SKIP LOCKED
                LIMIT @batch_size
            ), deleted AS (
                DELETE FROM libraries.library_change_journal AS journal
                WHERE journal.ctid = ANY(ARRAY(SELECT expired.ctid FROM expired))
                  AND journal.state = 'Removed'
                  AND journal.removed_expires_at <= @now
                RETURNING 1
            )
            SELECT count(*)::integer FROM deleted;
            """,
            [
                Parameter("now", NpgsqlDbType.TimestampTz, CleanupNow),
                Parameter("batch_size", NpgsqlDbType.Integer, CleanupBatchSize),
            ],
            cancellationToken);

    private static async Task<PlanEvidence> ExplainAsync(
        string connectionString,
        string sql,
        IReadOnlyList<NpgsqlParameter> parameters,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(
            cancellationToken);
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)\n{sql}",
            connection,
            transaction)
        {
            CommandTimeout = 30,
        };
        command.Parameters.AddRange(parameters.ToArray());
        string planJson = Assert.IsType<string>(
            await command.ExecuteScalarAsync(cancellationToken));
        using JsonDocument document = JsonDocument.Parse(planJson);
        JsonElement root = document.RootElement[0];
        JsonElement plan = root.GetProperty("Plan");
        var evidence = new PlanEvidence(
            root.GetProperty("Execution Time").GetDouble(),
            Convert.ToInt32(plan.GetProperty("Actual Rows").GetDouble()),
            [.. Traverse(plan).Select(node => node.Clone())],
            planJson);
        await transaction.RollbackAsync(cancellationToken);
        return evidence;
    }

    private static async Task<BenchmarkEvidence> MeasureAsync(
        Func<Task<PlanEvidence>> explain)
    {
        await explain();
        var samples = new List<PlanEvidence>(MeasurementSamples);
        for (int index = 0; index < MeasurementSamples; index++)
        {
            samples.Add(await explain());
        }

        double[] timings = [.. samples
            .Select(sample => sample.ExecutionMilliseconds)
            .Order()];
        return new BenchmarkEvidence(
            samples[^1],
            Percentile(timings, 0.50),
            Percentile(timings, 0.95));
    }

    private static double Percentile(double[] sortedValues, double percentile)
    {
        int index = Math.Clamp(
            (int)Math.Ceiling(percentile * sortedValues.Length) - 1,
            0,
            sortedValues.Length - 1);
        return sortedValues[index];
    }

    private static async Task<Guid> ReadDeepBaselineCursorAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT library_id
            FROM libraries.library_memberships
            WHERE account_id = @account_id
            ORDER BY library_id
            OFFSET @offset
            LIMIT 1;
            """,
            connection);
        command.Parameters.AddWithValue("account_id", AccountId);
        command.Parameters.AddWithValue("offset", DatasetSize / 2 - 1);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<string> ReadPostgreSqlVersionAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SHOW server_version;", connection);
        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private void WriteEvidence(
        string label,
        string postgreSqlVersion,
        PlanEvidence plan,
        BenchmarkEvidence? benchmark)
    {
        string indexes = string.Join(
            ", ",
            plan.Nodes
                .Where(node => node.TryGetProperty("Index Name", out _))
                .Select(node => node.GetProperty("Index Name").GetString())
                .Distinct(StringComparer.Ordinal));
        string measurements = benchmark is null
            ? "single-plan"
            : $"warm-p50={benchmark.P50Milliseconds:F3}ms, warm-p95={benchmark.P95Milliseconds:F3}ms";
        output.WriteLine(
            $"{label}: PostgreSQL={postgreSqlVersion}; {measurements}; " +
            $"explain={plan.ExecutionMilliseconds:F3}ms; rootRows={plan.ActualRows}; " +
            $"indexes=[{indexes}]");
        output.WriteLine($"{label}-plan-json: {plan.PlanJson}");
    }

    private static string RelationName(JsonElement node) =>
        node.TryGetProperty("Relation Name", out JsonElement relation)
            ? relation.GetString() ?? string.Empty
            : string.Empty;

    private static double WorkRows(JsonElement node) =>
        node.GetProperty("Actual Rows").GetDouble() *
        node.GetProperty("Actual Loops").GetDouble();

    private static NpgsqlParameter Parameter(
        string name,
        NpgsqlDbType type,
        object value) =>
        new(name, type) { Value = value };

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

    private sealed record PlanEvidence(
        double ExecutionMilliseconds,
        int ActualRows,
        JsonElement[] Nodes,
        string PlanJson);

    private sealed record BenchmarkEvidence(
        PlanEvidence Plan,
        double P50Milliseconds,
        double P95Milliseconds);
}
