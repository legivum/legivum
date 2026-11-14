using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed partial class LibraryMembershipJournalIntegrationTests
{
    private static readonly JsonSerializerOptions JournalJsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TenThousandMemberships_UseIndexedCaptureAndMeasureActualWriteCost()
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<LegivumDbContext>().GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, timeout.Token);
        (Guid account, Guid library) = await SeedAsync();
        await ExecuteAsync("""
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            SELECT md5('journal-library-' || i)::uuid, 'Private fixture', @account,
                md5('journal-request-' || i)::uuid, now(), now()
            FROM generate_series(1, 9999) i;
            INSERT INTO libraries.library_memberships (account_id, library_id, role, joined_at)
            SELECT @account, id, 'Editor', now() FROM libraries.libraries WHERE id <> @library;
            """, ("account", account), ("library", library));
        WriteTiming baseline = await MeasureWritesAsync(account, library, rounds: 5);
        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer'; ANALYZE libraries.library_memberships; ANALYZE libraries.library_change_journal;");
        Assert.Equal(10000L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));
        long before = await ScalarAsync<long>("SELECT current_version FROM libraries.account_library_sync_states");
        WriteTiming captured = await MeasureWritesAsync(account, library, rounds: 5);
        Assert.Equal(before + 1100, await ScalarAsync<long>("SELECT current_version FROM libraries.account_library_sync_states"));
        Assert.Equal(10000L, await ScalarAsync<long>("SELECT count(*) FROM libraries.library_change_journal"));

        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(timeout.Token);
        string current = await ScalarAsync<string>("SELECT role FROM libraries.library_memberships WHERE account_id = @account AND library_id = @library", ("account", account), ("library", library));
        await using NpgsqlCommand explain = CreateCommand(connection, """
            EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
            UPDATE libraries.library_memberships SET role = @role
            WHERE account_id = @account AND library_id = @library;
            """, ("account", account), ("library", library), ("role", current == "Viewer" ? "Editor" : "Viewer"));
        string json = (string)(await explain.ExecuteScalarAsync(timeout.Token))!;
        using JsonDocument plan = JsonDocument.Parse(json);
        JsonElement root = plan.RootElement[0];
        JsonElement[] nodes = JournalPlanNodes(root.GetProperty("Plan")).ToArray();
        JsonElement membershipLookup = Assert.Single(nodes, node =>
            node.TryGetProperty("Relation Name", out JsonElement relation) && relation.GetString() == "library_memberships" &&
            node.TryGetProperty("Index Name", out JsonElement name) &&
            name.GetString() is "pk_library_memberships" or "ix_library_memberships_account_library");
        Assert.Equal(1d, membershipLookup.GetProperty("Actual Rows").GetDouble());
        Assert.Equal(1d, membershipLookup.GetProperty("Actual Loops").GetDouble());
        string membershipIndex = membershipLookup.GetProperty("Index Name").GetString()!;
        string condition = membershipLookup.GetProperty("Index Cond").GetString()!;
        Assert.Contains("account_id =", condition, StringComparison.Ordinal);
        Assert.Contains("library_id =", condition, StringComparison.Ordinal);
        Assert.DoesNotContain(nodes, node => node.GetProperty("Node Type").GetString() == "Seq Scan");
        JsonElement trigger = Assert.Single(root.GetProperty("Triggers").EnumerateArray(),
            item => item.GetProperty("Trigger Name").GetString() == "capture_membership_change");
        Assert.Equal(1, trigger.GetProperty("Calls").GetInt32());
        await transaction.RollbackAsync(timeout.Token);

        // A clean rollback of EXPLAIN ANALYZE must not advance the watermark.
        Assert.Equal(before + 1100, await ScalarAsync<long>("SELECT current_version FROM libraries.account_library_sync_states"));
        Assert.Equal(2L, await ScalarAsync<long>("""
            SELECT count(*) FROM pg_index i
            WHERE i.indisunique AND i.indisvalid AND i.indisready
              AND i.indexrelid IN ('libraries.pk_account_library_sync_states'::regclass,
                  'libraries.pk_library_change_journal'::regclass)
            """));
        await WriteJournalArtifactAsync(new
        {
            datasetMemberships = 10000,
            protocol = "same database and connection protocol before/after migration; five rounds of20 warmups+200 role changes, prepared Npgsql UPDATE; seed/migration/EXPLAIN excluded from timings",
            baseline,
            captured,
            writeOverheadRatio = captured.MedianP95Milliseconds / baseline.MedianP95Milliseconds,
            journalRows = 10000,
            serverVersion = await ScalarAsync<string>("SHOW server_version"),
            plan = new
            {
                membershipIndex,
                membershipSequentialScan = false,
                triggerCalls = 1,
                triggerMilliseconds = trigger.GetProperty("Time").GetDouble(),
                executionMilliseconds = root.GetProperty("Execution Time").GetDouble(),
                scope = "actual production UPDATE and trigger timing; internal PL/pgSQL plans are not exposed by EXPLAIN. Its two ON CONFLICT writes use verified unique keys; no copied trigger SQL is executed by this test."
            }
        });
    }

    private async Task<WriteTiming> MeasureWritesAsync(Guid account, Guid library, int rounds)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand command = CreateCommand(connection,
            "UPDATE libraries.library_memberships SET role = @role WHERE account_id = @account AND library_id = @library",
            ("role", "Editor"), ("account", account), ("library", library));
        await command.PrepareAsync(timeout.Token);
        bool viewer = await ScalarAsync<string>("SELECT role FROM libraries.library_memberships WHERE account_id = @account AND library_id = @library", ("account", account), ("library", library)) == "Editor";
        var summaries = new List<object>();
        var p95 = new List<double>();
        for (int round = 0; round < rounds; round++)
        {
            var durations = new double[200];
            for (int index = -20; index < durations.Length; index++)
            {
                command.Parameters["role"].Value = viewer ? "Viewer" : "Editor";
                viewer = !viewer;
                long started = Stopwatch.GetTimestamp();
                Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
                if (index >= 0) durations[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
            Array.Sort(durations);
            p95.Add(durations[189]);
            summaries.Add(new { samples = durations.Length, p50Milliseconds = durations[99], p95Milliseconds = durations[189], maximumMilliseconds = durations[^1] });
        }
        return new WriteTiming(summaries, p95.Order().ElementAt(rounds / 2));
    }

    private sealed record WriteTiming(List<object> Rounds, double MedianP95Milliseconds);

    private static IEnumerable<JsonElement> JournalPlanNodes(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("Plans", out JsonElement children))
            foreach (JsonElement child in children.EnumerateArray())
                foreach (JsonElement nested in JournalPlanNodes(child)) yield return nested;
    }

    private static async Task WriteJournalArtifactAsync(object observations)
    {
        DirectoryInfo? root = new(Directory.GetCurrentDirectory());
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, ".legivum"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Journal benchmark root was not found.");
        string revision = Git("rev-parse", "HEAD").Trim();
        if (revision.Length != 40 || revision.Any(character => !Uri.IsHexDigit(character))) throw new InvalidOperationException("Invalid benchmark revision.");
        string json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            workItem = "M2-JRN-001",
            source = new { revision, dirty = Git("status", "--porcelain").Length != 0 },
            runner = new { framework = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription, processors = Environment.ProcessorCount, architecture = RuntimeInformation.ProcessArchitecture.ToString() },
            observations,
        }, JournalJsonOptions);
        string directory = Path.Combine(root.FullName, "artifacts", "performance", "M2-JRN-001",
            DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH-mm-ss-fff'Z'", CultureInfo.InvariantCulture) + "-p" + Environment.ProcessId);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "membership-journal.json");
        await File.WriteAllTextAsync(path + ".tmp", json + Environment.NewLine);
        File.Move(path + ".tmp", path);

        string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = root.FullName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("Benchmark Git metadata failed.");
            string output = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? output : throw new InvalidOperationException("Benchmark Git metadata failed.");
        }
    }
}
