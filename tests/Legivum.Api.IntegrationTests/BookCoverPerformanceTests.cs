using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Media.Features.Covers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Fact]
    [Trait("Category", "Performance")]
    public async Task MeasurePrivateCoverQueriesAndLatencyWithOneThousandCovers()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var recorder = new CoverQueryRecorder();
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddDbContext<LegivumDbContext>(
                options => options.AddInterceptors(recorder))));
        using HttpClient client = CreateCoverClient(host);
        (_, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid library = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        byte[] png = CreatePng(SKColors.Red);
        string path = "";
        for (int index = 0; index < 1000; index++)
        {
            Guid entry = await AddBookAsync(client, library, cookie, csrf, timeout.Token);
            path = $"/api/v1/libraries/{library:D}/catalog-entries/{entry:D}/cover";
            using HttpResponseMessage uploaded = await PutAsync(client, path, cookie, csrf,
                Guid.NewGuid(), 0, png, "image/png", timeout.Token);
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        }
        recorder.Enabled = true;
        using (HttpResponseMessage metadata = await GetAsync(client, path, cookie, timeout.Token))
            Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        recorder.Enabled = false;
        Assert.Equal(1, recorder.AccessProjections);
        Assert.Equal(1, recorder.MediaProjections);
        LatencySummary metadataTiming = await ApiPerformanceArtifact.MeasureAsync(() => ReadAsync(path));
        LatencySummary binaryTiming = await ApiPerformanceArtifact.MeasureAsync(() => ReadAsync(path + "/content"));

        var store = host.Services.GetRequiredService<ICoverObjectStore>();
        var inventory = new List<StoredCoverFile>();
        long inventoryStart = Stopwatch.GetTimestamp();
        int offset = 0;
        do
        {
            StoredCoverPage page = store.ReadOldFiles(DateTimeOffset.UtcNow.AddDays(1), 100, offset);
            inventory.AddRange(page.Files);
            offset = page.NextOffset;
        } while (offset != 0);
        double inventoryMilliseconds = Stopwatch.GetElapsedTime(inventoryStart).TotalMilliseconds;
        Assert.Equal(1000, inventory.Count);
        string scratch = Path.Combine(Path.GetTempPath(), "legivum-cover-copy-benchmark-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        double copyMilliseconds;
        try
        {
            long started = Stopwatch.GetTimestamp();
            foreach (StoredCoverFile file in inventory)
            {
                string name = file.Id.ToString("N") + ".jpg";
                File.Copy(Path.Combine(CoverRoot(host), name), Path.Combine(scratch, name));
            }
            copyMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        finally { Directory.Delete(scratch, recursive: true); }
        await ApiPerformanceArtifact.WriteAsync("private-cover-api", new
        {
            datasetBooks = 1000,
            covers = 1000,
            protocol = "in-process authenticated HTTP + real PostgreSQL and Linux filesystem; 20 warmups/200 samples; nearest-rank",
            metadata = metadataTiming,
            binary = binaryTiming,
            queryBudget = new { authorizationBindingProjections = recorder.AccessProjections, indexedMediaProjections = recorder.MediaProjections },
            filesystem = new
            {
                inventoryMilliseconds,
                copyMilliseconds,
                objectBytes = inventory.Sum(file => file.Bytes),
                scope = "bounded filesystem inventory and binary copy; excludes PostgreSQL dump and artifact verification"
            },
        }, timeout.Token);

        async Task ReadAsync(string requestPath)
        {
            using HttpResponseMessage response = await GetAsync(client, requestPath, cookie, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateHeaders(response);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(timeout.Token));
        }
    }

    private sealed class CoverQueryRecorder : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<(Guid Context, bool Access)> projections = new();
        internal bool Enabled { get; set; }
        internal int AccessProjections => projections.Count(item => item.Access);
        // A cleanup worker can use another context concurrently. Count only
        // the HTTP request context that also performed the access projection.
        internal int MediaProjections => projections.Count(item => !item.Access &&
            projections.Any(access => access.Access && access.Context == item.Context));

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context is { } context)
            {
                if (command.CommandText.Contains("catalog.library_editions", StringComparison.Ordinal))
                    projections.Enqueue((context.ContextId.InstanceId, true));
                else if (command.CommandText.Contains("book_covers", StringComparison.Ordinal))
                    projections.Enqueue((context.ContextId.InstanceId, false));
            }
            return ValueTask.FromResult(result);
        }
    }
}
