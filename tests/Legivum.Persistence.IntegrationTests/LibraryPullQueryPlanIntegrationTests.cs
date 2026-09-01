using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Legivum.Modules.Catalog;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Sync;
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
        CapturedCommand[] firstBaselineCommands = await CaptureBaselineCommandsAsync(
            services,
            connectionString,
            Guid.Empty,
            timeout.Token);
        CapturedCommand[] deepBaselineCommands = await CaptureBaselineCommandsAsync(
            services,
            connectionString,
            deepCursor,
            timeout.Token);
        CapturedCommand[] feedCommands = await CaptureFeedCommandsAsync(
            services,
            connectionString,
            timeout.Token);
        CapturedCommand[] cleanupCommands =
        [
            new(
                LibrarySyncCleanupService.CleanupCommandText,
                [
                    new CapturedParameter("now", NpgsqlDbType.TimestampTz, CleanupNow),
                    new CapturedParameter("batch_size", NpgsqlDbType.Integer, CleanupBatchSize),
                ]),
        ];
        PlanEvidence firstBaseline = await ExplainBatchAsync(
            connectionString,
            firstBaselineCommands,
            timeout.Token);
        BenchmarkEvidence baseline = await MeasureAsync(
            () => ExplainBatchAsync(connectionString, deepBaselineCommands, timeout.Token));
        BenchmarkEvidence feed = await MeasureAsync(
            () => ExplainBatchAsync(connectionString, feedCommands, timeout.Token));
        BenchmarkEvidence cleanup = await MeasureAsync(
            () => ExplainBatchAsync(connectionString, cleanupCommands, timeout.Token));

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

    private static async Task<CapturedCommand[]> CaptureBaselineCommandsAsync(
        ServiceProvider services,
        string connectionString,
        Guid afterLibraryId,
        CancellationToken cancellationToken)
    {
        var recorder = new QueryCommandRecorder();
        await using LegivumDbContext context = CreateQueryContext(
            services,
            connectionString,
            recorder);
        var reader = new LibraryPullProjectionReader(context);
        LibraryPullBaselinePage page = await reader.ReadBaselineAsync(
            AccountId,
            DatasetSize,
            afterLibraryId == Guid.Empty ? null : afterLibraryId,
            BaselinePageSize,
            cancellationToken);
        Assert.Equal(BaselinePageSize, page.Items.Count);
        Assert.True(page.HasMore);
        Assert.Equal(2, recorder.Commands.Count);
        return [.. recorder.Commands];
    }

    private static async Task<CapturedCommand[]> CaptureFeedCommandsAsync(
        ServiceProvider services,
        string connectionString,
        CancellationToken cancellationToken)
    {
        var recorder = new QueryCommandRecorder();
        await using LegivumDbContext context = CreateQueryContext(
            services,
            connectionString,
            recorder);
        var reader = new LibraryPullProjectionReader(context);
        LibraryPullChangePage page = await reader.ReadChangesAsync(
            AccountId,
            DatasetSize / 2,
            DatasetSize,
            FeedPageSize,
            cancellationToken);
        Assert.Equal(FeedPageSize, page.Items.Count);
        Assert.True(page.HasMore);
        Assert.Single(recorder.Commands);
        return [.. recorder.Commands];
    }

    private static async Task<PlanEvidence> ExplainBatchAsync(
        string connectionString,
        IReadOnlyList<CapturedCommand> commands,
        CancellationToken cancellationToken)
    {
        Assert.NotEmpty(commands);
        PlanEvidence[] plans = await Task.WhenAll(commands.Select(command =>
            ExplainAsync(connectionString, command, cancellationToken)));
        return new PlanEvidence(
            plans.Sum(plan => plan.ExecutionMilliseconds),
            plans[0].ActualRows,
            [.. plans.SelectMany(plan => plan.Nodes)],
            string.Join(Environment.NewLine, plans.Select(plan => plan.PlanJson)));
    }

    private static async Task<PlanEvidence> ExplainAsync(
        string connectionString,
        CapturedCommand captured,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(
            cancellationToken);
        await using var command = new NpgsqlCommand(
            $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)\n{captured.CommandText}",
            connection,
            transaction)
        {
            CommandTimeout = 30,
        };
        command.Parameters.AddRange(
            captured.Parameters
                .Select(parameter => new NpgsqlParameter(parameter.Name, parameter.Type)
                {
                    Value = parameter.Value,
                })
                .ToArray());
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

    private sealed class QueryCommandRecorder : DbCommandInterceptor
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
                    .. command.Parameters.Cast<NpgsqlParameter>().Select(parameter =>
                        new CapturedParameter(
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

    private sealed record BenchmarkEvidence(
        PlanEvidence Plan,
        double P50Milliseconds,
        double P95Milliseconds);
}
