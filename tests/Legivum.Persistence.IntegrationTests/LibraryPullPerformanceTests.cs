using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

[CollectionDefinition("Library sync performance", DisableParallelization = true)]
public sealed class LibraryPullPerformanceGroup;

[Collection("Library sync performance")]
public sealed class LibraryPullPerformanceTests : LibrarySyncIntegrationTest
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TenThousandMembershipsAndRemovals_UseBoundedProductionPlansAndMeasureLatency()
    {
        Guid account = await SeedAccountAsync(Guid.Parse("11111111-1111-4111-8111-111111111111"));
        await ExecuteSqlAsync("""
            INSERT INTO libraries.libraries(id,name,created_by_account_id,creation_request_id,created_at,updated_at)
            SELECT md5('pull-library-' || i)::uuid,'Performance fixture',@account,md5('pull-request-' || i)::uuid,now(),now()
            FROM generate_series(1,20000) i;
            INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
            SELECT @account,id,'Viewer',now() FROM libraries.libraries;
            DELETE FROM libraries.library_memberships
            WHERE library_id IN (SELECT md5('pull-library-' || i)::uuid FROM generate_series(10001,20000) i);
            UPDATE libraries.library_change_journal SET occurred_at=now()-interval '36 days' WHERE state='Removed';
            INSERT INTO libraries.account_library_sync_states(account_id,current_version)
            SELECT ('00000000-0000-4000-8000-' || lpad(to_hex(i),12,'0'))::uuid,1 FROM generate_series(1,10000) i;
            ANALYZE libraries.libraries;
            ANALYZE libraries.library_memberships;
            ANALYZE libraries.library_change_journal;
            ANALYZE libraries.account_library_sync_states;
            """, ("account", account));
        Assert.Equal(10000L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_memberships"));
        Assert.Equal(10000L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal WHERE state='Removed'"));
        Guid incarnation = await ScalarAsync<Guid>("SELECT incarnation FROM libraries.library_sync_stream");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var plans = new Dictionary<string, JsonElement>();
        var timings = new Dictionary<string, object>();
        foreach (int limit in new[] { 100, 500 })
        {
            plans[$"baseline{limit}"] = await ExplainAsync(LibraryPullReader.BaselineFirstSql,
                ("account", account), ("target", 30000L), ("limit", limit + 1));
            plans[$"changes{limit}"] = await ExplainAsync(LibraryPullReader.ChangesSql,
                ("account", account), ("after", 0L), ("target", 30000L), ("limit", limit + 1));
            AssertIndexedPage(plans[$"baseline{limit}"], limit + 1);
            AssertIndexedPage(plans[$"changes{limit}"], limit + 1);
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            var reader = scope.ServiceProvider.GetRequiredService<ILibraryPullReader>();
            timings[$"baseline{limit}"] = await MeasureAsync(async () =>
            {
                LibraryPullPage page = await reader.ReadAsync(new LibraryPullQuery(account, limit), CancellationToken);
                Assert.Equal(limit, page.Items.Count);
                Assert.False(page.IsStale);
            });
            var position = new LibraryPullPosition(LibraryPullPhase.Changes, incarnation, 0, 30000);
            timings[$"changes{limit}"] = await MeasureAsync(async () =>
            {
                LibraryPullPage page = await reader.ReadAsync(new LibraryPullQuery(account, limit, position), CancellationToken);
                Assert.Equal(limit, page.Items.Count);
                Assert.False(page.IsStale);
            });
        }
        plans["candidateWindow"] = await ExplainAsync(LibrarySyncRetention.FirstCandidatesSql, ("cutoff", now.AddDays(-35)));
        JsonElement[] candidateNodes = Nodes(plans["candidateWindow"].GetProperty("Plan")).ToArray();
        JsonElement accountWindow = Assert.Single(candidateNodes,
            node => node.TryGetProperty("Subplan Name", out JsonElement name) && name.GetString() == "CTE account_window");
        Assert.Equal(500d, accountWindow.GetProperty("Actual Rows").GetDouble());
        JsonElement expiredSeek = Assert.Single(candidateNodes,
            node => node.TryGetProperty("Index Name", out JsonElement name) && name.GetString() == "ix_library_change_journal_expired_removed");
        Assert.Equal(500d, expiredSeek.GetProperty("Actual Loops").GetDouble());
        Assert.InRange(expiredSeek.GetProperty("Actual Rows").GetDouble(), 0d, 1d);
        Assert.DoesNotContain(candidateNodes, node => node.GetProperty("Node Type").GetString() == "Seq Scan");
        plans["purge500"] = await ExplainAsync(LibrarySyncRetention.PurgeAccountSql,
            ("account", account), ("cutoff", now.AddDays(-35)));
        if (Nodes(plans["purge500"].GetProperty("Plan")).Any(node => node.GetProperty("Node Type").GetString() == "Seq Scan"))
        {
            await WriteArtifactAsync(new { stage = "purge-plan-failure", plans });
            Assert.Fail("The production purge plan scanned an unbounded table; see the library-pull.json artifact.");
        }
        await using (AsyncServiceScope scope = Services.CreateAsyncScope())
        {
            var retention = scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>();
            timings["candidateWindow500"] = await MeasureAsync(async () =>
            {
                LibrarySyncCleanupProgress batch = await retention.RunBatchAsync(null, now, CancellationToken);
                Assert.Equal(500, batch.Scanned);
                Assert.Equal(0, batch.Deleted);
            });
            var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
            Guid lastEmpty = Guid.Parse("00000000-0000-4000-8000-000000002710");
            timings["purge500WithinCallerTransaction"] = await MeasureAsync(async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
                LibrarySyncCleanupProgress batch = await retention.RunBatchAsync(lastEmpty, now, CancellationToken);
                Assert.Equal(500, batch.Deleted);
                await transaction.RollbackAsync(CancellationToken);
            });
        }
        Assert.Equal(0L, await ScalarAsync<long>("SELECT purged_through_version FROM libraries.account_library_sync_states WHERE account_id=@account", ("account", account)));
        Assert.Equal(10000L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal WHERE state='Removed'"));
        await WriteArtifactAsync(new
        {
            dataset = new { memberships = 10000, upsertedSignals = 10000, expiredRemovals = 10000, emptyAccountPrefix = 10000 },
            protocol = "serial real PostgreSQL; actual reader and cleanup services; 20 warmups + 200 samples per path; cleanup mutation includes caller BEGIN/ROLLBACK to keep the dataset stable, not production commit latency; no HTTP/crypto in these timings",
            serverVersion = await ScalarAsync<string>("SHOW server_version"),
            timings,
            plans,
        });
    }

    private async Task<JsonElement> ExplainAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(CancellationToken);
        await using NpgsqlCommand command = CreateCommand(connection, "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql, parameters);
        command.Transaction = transaction;
        using JsonDocument plan = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(CancellationToken))!);
        JsonElement result = plan.RootElement[0].Clone();
        await transaction.RollbackAsync(CancellationToken);
        return result;
    }

    private static void AssertIndexedPage(JsonElement plan, int lookahead)
    {
        JsonElement root = plan.GetProperty("Plan");
        Assert.Equal("Limit", root.GetProperty("Node Type").GetString());
        Assert.Equal((double)lookahead, root.GetProperty("Actual Rows").GetDouble());
        Assert.DoesNotContain(Nodes(root), node => node.GetProperty("Node Type").GetString() == "Seq Scan");
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("Plans", out JsonElement children))
            foreach (JsonElement child in children.EnumerateArray())
                foreach (JsonElement descendant in Nodes(child)) yield return descendant;
    }

    private static async Task<object> MeasureAsync(Func<Task> action)
    {
        for (int warmup = 0; warmup < 20; warmup++) await action();
        double[] durations = new double[200];
        for (int sample = 0; sample < durations.Length; sample++)
        {
            long started = Stopwatch.GetTimestamp();
            await action();
            durations[sample] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(durations);
        return new { samples = durations.Length, errors = 0, p50Milliseconds = durations[99], p95Milliseconds = durations[189], maximumMilliseconds = durations[^1] };
    }

    private async Task WriteArtifactAsync(object observations)
    {
        DirectoryInfo? root = new(Directory.GetCurrentDirectory());
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, ".legivum"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("The benchmark repository was not found.");
        string revision = Git("rev-parse", "HEAD").Trim();
        string json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            source = new { revision, dirty = Git("status", "--porcelain").Length != 0 },
            runner = new { framework = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription, processors = Environment.ProcessorCount },
            observations,
        }, JsonOptions);
        string directory = Path.Combine(root.FullName, "artifacts", "performance", "M2-PULL-002",
            DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH-mm-ss-fff'Z'", CultureInfo.InvariantCulture) + "-p" + Environment.ProcessId);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "library-pull.json"), json + Environment.NewLine, CancellationToken);

        string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = root.FullName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("The benchmark metadata failed.");
            string output = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? output : throw new InvalidOperationException("The benchmark metadata failed.");
        }
    }
}
