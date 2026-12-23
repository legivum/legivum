using System.Net;
using System.Text.Json;
using Legivum.Modules.Media.Contracts;
using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task Upload_RechecksRoleAndMembershipAfterReadingInput(bool removeMembership)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = CreateCoverClient(factory);
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<BookCoverService>();
        using var input = new PausingCoverInput(CreatePng(SKColors.Red));

        Task<BookCoverMutationResult> upload = service.UploadAsync(accountId, libraryId, entryId, CoverSide.Front,
            0, Guid.NewGuid(), input, timeout.Token);
        await input.Started.Task.WaitAsync(timeout.Token);
        try
        {
            if (removeMembership)
            {
                await using var connection = new NpgsqlConnection(factory.ConnectionString);
                await connection.OpenAsync(timeout.Token);
                await using var command = new NpgsqlCommand("""
                    DELETE FROM libraries.library_memberships
                    WHERE library_id = @library_id AND account_id = @account_id
                    """, connection);
                command.Parameters.AddWithValue("library_id", libraryId);
                command.Parameters.AddWithValue("account_id", accountId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
            }
            else
            {
                await SetRoleAsync(libraryId, accountId, "Viewer", timeout.Token);
            }
        }
        finally
        {
            input.Continue.TrySetResult();
        }

        BookCoverMutationResult result = await upload;
        Assert.Equal(removeMembership ? BookCoverStatus.NotFound : BookCoverStatus.Forbidden, result.Status);
        Assert.Null(result.Cover);
        Assert.Empty(Directory.EnumerateFiles(CoverRoot(factory)));
        Assert.Equal(0, await CountMediaRowsAsync("media.book_covers", timeout.Token));
        Assert.Equal(0, await CountMediaRowsAsync("media.cover_operations", timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConcurrentUpload_IsBoundedAndMembershipRevocationWaitsForFinalization()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var files = new FaultInjectingCoverStore(factory.Services.GetRequiredService<ICoverObjectStore>())
        {
            PauseWrite = true,
        };
        using WebApplicationFactory<Program> host = WithCoverStore(files);
        using HttpClient client = CreateCoverClient(host);
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        byte[] image = CreatePng(SKColors.Red);
        Task<HttpResponseMessage> first = PutAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 0, image, "image/png", timeout.Token);
        await files.Written.Task.WaitAsync(timeout.Token);

        await using var revokeConnection = new NpgsqlConnection(factory.ConnectionString);
        await revokeConnection.OpenAsync(timeout.Token);
        await using var revokeCommand = new NpgsqlCommand("""
            UPDATE libraries.library_memberships SET role = 'Viewer'
            WHERE library_id = @library_id AND account_id = @account_id
            """, revokeConnection);
        revokeCommand.Parameters.AddWithValue("library_id", libraryId);
        revokeCommand.Parameters.AddWithValue("account_id", accountId);
        try
        {
            using HttpResponseMessage concurrent = await PutAsync(client, path, cookie, csrf,
                Guid.NewGuid(), 0, image, "image/png", timeout.Token);
            await AssertProblemAsync(concurrent, HttpStatusCode.ServiceUnavailable,
                "legivum.media.cover_unavailable", timeout.Token);
            Assert.Equal(TimeSpan.FromSeconds(2), concurrent.Headers.RetryAfter?.Delta);

            Task<int> revoke = revokeCommand.ExecuteNonQueryAsync(timeout.Token);
            await WaitForMembershipLockAsync(revokeConnection.ProcessID, timeout.Token);
            Assert.False(revoke.IsCompleted);
            files.Continue.TrySetResult();
            using HttpResponseMessage uploaded = await first;
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
            Assert.Equal(1, await revoke);
        }
        finally
        {
            files.Continue.TrySetResult();
        }

        using (HttpResponseMessage forbidden = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 1, image, "image/png", timeout.Token))
        {
            await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden,
                "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        await SetRoleAsync(libraryId, accountId, "Owner", timeout.Token);
        using HttpResponseMessage stale = await PutAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 0, image, "image/png", timeout.Token);
        await AssertProblemAsync(stale, HttpStatusCode.Conflict,
            "legivum.media.cover_revision_conflict", timeout.Token);
        Assert.Single(Directory.EnumerateFiles(CoverRoot(host)));
        Assert.Equal(1, await CountMediaRowsAsync("media.cover_operations", timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task StorageRollbackAndCleanupRetry_PreserveReadyBytesAndRemoveOnlyRetiredOrOrphanFiles()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var files = new FaultInjectingCoverStore(factory.Services.GetRequiredService<ICoverObjectStore>());
        using WebApplicationFactory<Program> host = WithCoverStore(files);
        using HttpClient client = CreateCoverClient(host);
        (_, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        using (HttpResponseMessage initial = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 0, CreatePng(SKColors.Red), "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        }
        string root = CoverRoot(host);
        string originalFile = Assert.Single(Directory.EnumerateFiles(root));
        byte[] originalBytes = await File.ReadAllBytesAsync(originalFile, timeout.Token);
        files.FailAfterWrite = true;
        Guid replacement = Guid.NewGuid();
        byte[] blue = CreatePng(SKColors.Blue);
        using (HttpResponseMessage failed = await PutAsync(client, path, cookie, csrf,
                   replacement, 1, blue, "image/png", timeout.Token))
        {
            await AssertProblemAsync(failed, HttpStatusCode.ServiceUnavailable,
                "legivum.media.cover_unavailable", timeout.Token);
        }
        Assert.Equal(2, Directory.EnumerateFiles(root).Count());
        using (HttpResponseMessage metadata = await GetAsync(client, path, cookie, timeout.Token))
        {
            using JsonDocument body = await ReadJsonAsync(metadata, timeout.Token);
            Assert.Equal(1, body.RootElement.GetProperty("revision").GetInt64());
        }
        await AssertCoverBytesAsync(client, path, cookie, originalBytes, timeout.Token);

        // Include the Ready file in the aged scan to prove ownership, not age
        // alone, decides deletion. Failed publication left one unowned orphan.
        foreach (string file in Directory.EnumerateFiles(root))
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-25));
        }
        using var worker = new CoverCleanupWorker(host.Services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, host.Services.GetRequiredService<IOptions<CoverStorageOptions>>(),
            NullLogger<CoverCleanupWorker>.Instance);
        await worker.RunOnceAsync(timeout.Token);
        Assert.Equal(originalFile, Assert.Single(Directory.EnumerateFiles(root)));
        await AssertCoverBytesAsync(client, path, cookie, originalBytes, timeout.Token);

        files.FailAfterWrite = false;
        using (HttpResponseMessage replaced = await PutAsync(client, path, cookie, csrf,
                   replacement, 1, blue, "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        }
        string readyFile = Assert.Single(Directory.EnumerateFiles(root), file => file != originalFile);
        byte[] readyBytes = await File.ReadAllBytesAsync(readyFile, timeout.Token);
        files.FailAfterDeleteOnce = true;
        await Assert.ThrowsAsync<IOException>(() => worker.RunOnceAsync(timeout.Token));
        Assert.False(File.Exists(originalFile));
        Assert.Equal(2, await CountMediaRowsAsync("media.cover_objects", timeout.Token));
        await AssertCoverBytesAsync(client, path, cookie, readyBytes, timeout.Token);

        // The unlink succeeded but its DB transaction rolled back. Missing
        // retired bytes must be harmless when the durable intent is retried.
        await worker.RunOnceAsync(timeout.Token);
        Assert.Equal(readyFile, Assert.Single(Directory.EnumerateFiles(root)));
        Assert.Equal(1, await CountMediaRowsAsync("media.cover_objects", timeout.Token));
        await AssertCoverBytesAsync(client, path, cookie, readyBytes, timeout.Token);

        await File.WriteAllBytesAsync(readyFile, new byte[readyBytes.Length], timeout.Token);
        using HttpResponseMessage corrupt = await GetAsync(client, path + "/content", cookie, timeout.Token);
        await AssertProblemAsync(corrupt, HttpStatusCode.ServiceUnavailable,
            "legivum.media.cover_unavailable", timeout.Token);
        AssertPrivateHeaders(corrupt);
    }

    private WebApplicationFactory<Program> WithCoverStore(ICoverObjectStore files) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICoverObjectStore>();
            services.AddSingleton(files);
        }));

    private static HttpClient CreateCoverClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

    private static string CoverRoot(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<IOptions<CoverStorageOptions>>().Value.RootPath;

    private async Task<long> CountMediaRowsAsync(string table, CancellationToken cancellationToken)
    {
        string sql = table switch
        {
            "media.book_covers" => "SELECT count(*) FROM media.book_covers",
            "media.cover_objects" => "SELECT count(*) FROM media.cover_objects",
            "media.cover_operations" => "SELECT count(*) FROM media.cover_operations",
            _ => throw new ArgumentOutOfRangeException(nameof(table)),
        };
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Assert.IsType<long>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task WaitForMembershipLockAsync(int processId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT cardinality(pg_blocking_pids(@pid)) > 0", connection);
        command.Parameters.AddWithValue("pid", processId);
        while (!Assert.IsType<bool>(await command.ExecuteScalarAsync(cancellationToken)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private static async Task AssertCoverBytesAsync(HttpClient client, string path, string cookie,
        byte[] expected, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await GetAsync(client, path + "/content", cookie, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    private sealed class PausingCoverInput(byte[] bytes) : MemoryStream(bytes)
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Continue.Task.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class FaultInjectingCoverStore(ICoverObjectStore inner) : ICoverObjectStore
    {
        private int readCount;
        internal bool FailAfterWrite { get; set; }
        internal bool FailAfterDeleteOnce { get; set; }
        internal bool PauseWrite { get; init; }
        internal bool PauseRead { get; init; }
        internal TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WriteAsync(Guid id, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            await inner.WriteAsync(id, bytes, cancellationToken);
            Written.TrySetResult();
            if (PauseWrite) await Continue.Task.WaitAsync(cancellationToken);
            if (FailAfterWrite) throw new IOException("Simulated failure after durable publication.");
        }

        public async Task<byte[]> ReadAsync(Guid id, int expectedBytes, string expectedSha256, CancellationToken cancellationToken)
        {
            ReadStarted.TrySetResult();
            if (PauseRead && Interlocked.Increment(ref readCount) == 1)
                await Continue.Task.WaitAsync(cancellationToken);
            return await inner.ReadAsync(id, expectedBytes, expectedSha256, cancellationToken);
        }

        public void Delete(Guid id)
        {
            inner.Delete(id);
            if (!FailAfterDeleteOnce) return;
            FailAfterDeleteOnce = false;
            throw new IOException("Simulated failure after durable unlink.");
        }

        public StoredCoverPage ReadOldFiles(DateTimeOffset before, int limit, int offset) =>
            inner.ReadOldFiles(before, limit, offset);
    }
}
