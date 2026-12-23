using System.Net;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Spine_LivesBesideTheCoverAndGivesTheShelfItsWidth()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = CreateCoverClient(factory);
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        string spine = path + "/spine";
        byte[] narrow = CreatePng(SKColors.Green, 30, 200);

        using (HttpResponseMessage anonymous = await GetAsync(client, spine + "/content", null, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        using (HttpResponseMessage missing = await GetAsync(client, spine + "/content", cookie, timeout.Token))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound,
                "legivum.media.cover_not_found", timeout.Token);
        }
        using (HttpResponseMessage missingCsrf = await PutAsync(client, spine, cookie, null,
                   Guid.NewGuid(), 0, narrow, "image/png", timeout.Token))
        {
            await AssertProblemAsync(missingCsrf, HttpStatusCode.BadRequest,
                "legivum.media.cover_csrf_invalid", timeout.Token);
        }
        using (HttpResponseMessage lying = await PutAsync(client, spine, cookie, csrf,
                   Guid.NewGuid(), 0, CreatePng(SKColors.Green, 200, 30), "image/png", timeout.Token))
        {
            await AssertProblemAsync(lying, HttpStatusCode.UnprocessableEntity,
                "legivum.media.cover_image_invalid", timeout.Token);
        }
        Assert.Null(await ReadSpineAspectAsync(client, libraryId, cookie, timeout.Token));

        await AssertChangeAsync(await PutAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 0, CreatePng(SKColors.Red), "image/png", timeout.Token), 1, true, false, timeout.Token);
        Guid spineUpload = Guid.NewGuid();
        await AssertChangeAsync(await PutAsync(client, spine, cookie, csrf,
            spineUpload, 1, narrow, "image/png", timeout.Token), 2, true, true, timeout.Token);
        // The same key and bytes on the other side of the book is another request.
        using (HttpResponseMessage crossed = await PutAsync(client, path, cookie, csrf,
                   spineUpload, 1, narrow, "image/png", timeout.Token))
        {
            await AssertProblemAsync(crossed, HttpStatusCode.Conflict,
                "legivum.media.cover_revision_conflict", timeout.Token);
        }
        Assert.Equal(0.15, await ReadSpineAspectAsync(client, libraryId, cookie, timeout.Token));

        await SetRoleAsync(libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage content = await GetAsync(client, spine + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
            AssertPrivateHeaders(content);
            using SKBitmap image = SKBitmap.Decode(await content.Content.ReadAsByteArrayAsync(timeout.Token));
            Assert.Equal((30, 200), (image.Width, image.Height));
        }
        using (HttpResponseMessage denied = await PutAsync(client, spine, cookie, csrf,
                   Guid.NewGuid(), 2, narrow, "image/png", timeout.Token))
        {
            await AssertProblemAsync(denied, HttpStatusCode.Forbidden,
                "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        using (HttpResponseMessage denied = await DeleteAsync(client, spine, cookie, csrf,
                   Guid.NewGuid(), 2, timeout.Token))
        {
            await AssertProblemAsync(denied, HttpStatusCode.Forbidden,
                "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        using (HttpResponseMessage elsewhere = await GetAsync(client,
                   $"/api/v1/libraries/{Guid.NewGuid():D}/catalog-entries/{entryId:D}/cover/spine/content",
                   cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }
        await SetRoleAsync(libraryId, accountId, "Owner", timeout.Token);

        await AssertChangeAsync(await DeleteAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 2, timeout.Token), 3, false, true, timeout.Token);
        // A replay answers as the first request did, not with today's state.
        await AssertChangeAsync(await PutAsync(client, spine, cookie, csrf,
            spineUpload, 1, narrow, "image/png", timeout.Token), 2, true, true, timeout.Token);
        await AssertChangeAsync(await DeleteAsync(client, spine, cookie, csrf,
            Guid.NewGuid(), 3, timeout.Token), 4, false, false, timeout.Token);
        Assert.Null(await ReadSpineAspectAsync(client, libraryId, cookie, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Spine_IsKeptByCleanupGuardedByTheDatabaseAndRetiredByARollback()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = CreateCoverClient(factory);
        (_, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        string spine = path + "/spine";
        await AssertChangeAsync(await PutAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 0, CreatePng(SKColors.Red), "image/png", timeout.Token), 1, true, false, timeout.Token);
        await AssertChangeAsync(await PutAsync(client, spine, cookie, csrf,
            Guid.NewGuid(), 1, CreatePng(SKColors.Green, 30, 200), "image/png", timeout.Token), 2, true, true, timeout.Token);
        await AssertChangeAsync(await PutAsync(client, spine, cookie, csrf,
            Guid.NewGuid(), 2, CreatePng(SKColors.Blue, 40, 200), "image/png", timeout.Token), 3, true, true, timeout.Token);

        foreach (string file in Directory.EnumerateFiles(CoverRoot(factory)))
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-25));
        }
        using var worker = new CoverCleanupWorker(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, factory.Services.GetRequiredService<IOptions<CoverStorageOptions>>(),
            NullLogger<CoverCleanupWorker>.Instance);
        await worker.RunOnceAsync(timeout.Token);
        Assert.Equal(2, Directory.EnumerateFiles(CoverRoot(factory)).Count());
        using (HttpResponseMessage content = await GetAsync(client, spine + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        }

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(timeout.Token);
        await using var retire = new NpgsqlCommand("""
            UPDATE media.cover_objects SET state = 'PendingDelete'
            WHERE id IN (SELECT spine_object_id FROM media.book_covers)
            """, connection);
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => retire.ExecuteNonQueryAsync(timeout.Token));
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IMigrator migrator = scope.ServiceProvider.GetRequiredService<LegivumDbContext>()
            .Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261213172439_AccentFoldedSearchKeys", timeout.Token);
        await using (var states = new NpgsqlCommand(
            "SELECT string_agg(state, ',' ORDER BY state) FROM media.cover_objects", connection))
        {
            Assert.Equal("PendingDelete,Ready", await states.ExecuteScalarAsync(timeout.Token));
        }
        await migrator.MigrateAsync(cancellationToken: timeout.Token);
        await AssertChangeAsync(await PutAsync(client, spine, cookie, csrf,
            Guid.NewGuid(), 3, CreatePng(SKColors.Green, 30, 200), "image/png", timeout.Token), 4, true, true, timeout.Token);
    }

    private static async Task AssertChangeAsync(HttpResponseMessage response, long revision,
        bool present, bool spinePresent, CancellationToken cancellationToken)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
            Assert.Equal(revision, body.RootElement.GetProperty("revision").GetInt64());
            Assert.Equal(present, body.RootElement.GetProperty("present").GetBoolean());
            Assert.Equal(spinePresent, body.RootElement.GetProperty("spinePresent").GetBoolean());
        }
    }

    private static async Task<double?> ReadSpineAspectAsync(HttpClient client, Guid libraryId,
        string cookie, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await GetAsync(
            client, $"/api/v1/libraries/{libraryId:D}/books", cookie, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        JsonElement aspect = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("spineAspect");
        return aspect.ValueKind == JsonValueKind.Null ? null : aspect.GetDouble();
    }
}
