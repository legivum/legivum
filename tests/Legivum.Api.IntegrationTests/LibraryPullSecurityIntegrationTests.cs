using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class LibraryPullIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task InvalidAndStaleCursors_ReturnStablePrivateProblemsWithoutDisclosure()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        Guid library = await SeedLibraryAsync(account);
        using HttpResponseMessage baseline = await GetAsync(client, cookie);
        using JsonDocument body = await ReadJsonAsync(baseline);
        string valid = body.RootElement.GetProperty("nextCursor").GetString()!;
        IDataProtector protector = Protector(account);
        byte[] original = protector.Unprotect(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(valid));
        var invalid = new List<string>
        {
            "", "invalid-cursor-marker", new('A', 2049), valid + "=",
            valid[..20] + (valid[20] == 'A' ? 'B' : 'A') + valid[21..],
            Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
                Protector(Guid.NewGuid()).Protect(original)),
        };
        byte[] unknown = [.. original];
        unknown[0] = 2;
        invalid.Add(Protect(account, unknown));
        factory.CapturedLogs.Clear();
        foreach (string cursor in invalid)
        {
            using HttpResponseMessage response = await GetAsync(client, cookie, "?cursor=" + Uri.EscapeDataString(cursor));
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "legivum.sync.cursor_invalid");
            string problem = await response.Content.ReadAsStringAsync(CancellationToken);
            if (cursor.Length > 0) Assert.DoesNotContain(cursor, problem, StringComparison.Ordinal);
            Assert.DoesNotContain(library.ToString("D"), problem, StringComparison.Ordinal);
        }
        byte[] expired = [.. original];
        BinaryPrimitives.WriteInt64BigEndian(expired.AsSpan(66, 8), DateTimeOffset.UtcNow.AddDays(-31).UtcTicks);
        byte[] restored = [.. original];
        Guid.NewGuid().TryWriteBytes(restored.AsSpan(18, 16));
        byte[] future = [.. original];
        BinaryPrimitives.WriteInt64BigEndian(future.AsSpan(34, 8), 2);
        BinaryPrimitives.WriteInt64BigEndian(future.AsSpan(42, 8), 2);
        var stale = new[] { Protect(account, expired), Protect(account, restored), Protect(account, future) };
        foreach (string cursor in stale)
        {
            using HttpResponseMessage response = await GetAsync(client, cookie, "?cursor=" + cursor);
            await AssertProblemAsync(response, HttpStatusCode.Gone, "legivum.sync.cursor_stale");
            Assert.DoesNotContain(cursor, await response.Content.ReadAsStringAsync(CancellationToken), StringComparison.Ordinal);
        }
        foreach (string limit in new[] { "", "0", "501", "-1", "+1", "1.5", "9999999999999999", "1&limit=2", "abc" })
        {
            using HttpResponseMessage response = await GetAsync(client, cookie, "?limit=" + limit);
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "legivum.sync.limit_invalid");
        }
        string logs = string.Join('\n', factory.CapturedLogs.Snapshot());
        foreach (string cursor in invalid.Concat(stale).Append(valid).Where(value => value.Length > 0))
            Assert.DoesNotContain(cursor, logs, StringComparison.Ordinal);
        Assert.DoesNotContain("Private pull name", logs, StringComparison.Ordinal);
        Assert.DoesNotContain("Private pull description", logs, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AdminWithoutMembership_SeesNoPublicOrPrivateLibraries()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        Guid other = Guid.NewGuid();
        await ExecuteAsync("""
            INSERT INTO identity.accounts(id,username,normalized_username,status,is_instance_admin,security_stamp,created_at,updated_at)
            VALUES(@other,'OtherPullOwner','OTHERPULLOWNER','Active',FALSE,gen_random_uuid(),now(),now())
            """, ("other", other));
        await SeedLibraryAsync(other);
        await ExecuteAsync("UPDATE libraries.libraries SET is_visible_on_profile=TRUE");
        using HttpResponseMessage response = await GetAsync(client, cookie);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response);
        Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain(other.ToString("D"), body.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Private pull name", body.RootElement.GetRawText(), StringComparison.Ordinal);
        _ = account;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ApiVersions_AreStringsAboveJavascriptSafeIntegerRange()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        await SeedLibraryAsync(account);
        await ExecuteAsync("UPDATE libraries.account_library_sync_states SET current_version=9007199254740992");
        await ExecuteAsync("UPDATE libraries.library_memberships SET role='Viewer'");
        using HttpResponseMessage response = await GetAsync(client, cookie);
        using JsonDocument body = await ReadJsonAsync(response);
        JsonElement item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.String, item.GetProperty("version").ValueKind);
        Assert.Equal("9007199254740993", item.GetProperty("version").GetString());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BacklogRetainsLineage_AndCaughtUpAloneRenewsConfiguredLease()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        await SeedLibraryAsync(account);
        await SeedLibraryAsync(account);
        using HttpResponseMessage baseline = await GetAsync(client, cookie);
        using JsonDocument first = await ReadJsonAsync(baseline);
        byte[] payload = Unprotect(account, first.RootElement.GetProperty("nextCursor").GetString()!);
        DateTimeOffset started = DateTimeOffset.UtcNow.AddDays(-2);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(34, 8), 0);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), started.UtcTicks);
        using var configured = factory.WithWebHostBuilder(builder => builder.UseSetting("LibrarySync:AccessLeaseDays", "60"));
        using HttpClient configuredClient = Client(configured);
        using HttpResponseMessage page = await GetAsync(configuredClient, cookie, "?limit=1&cursor=" + Protect(account, payload));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using JsonDocument pageBody = await ReadJsonAsync(page);
        Assert.True(pageBody.RootElement.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, pageBody.RootElement.GetProperty("offlineAccessExpiresAt").ValueKind);
        string next = pageBody.RootElement.GetProperty("nextCursor").GetString()!;
        Assert.Equal(started.UtcTicks, BinaryPrimitives.ReadInt64BigEndian(Unprotect(account, next).AsSpan(66, 8)));
        using HttpResponseMessage caughtUp = await GetAsync(configuredClient, cookie, "?limit=1&cursor=" + next);
        using JsonDocument caughtBody = await ReadJsonAsync(caughtUp);
        Assert.False(caughtBody.RootElement.GetProperty("hasMore").GetBoolean());
        DateTimeOffset expiry = caughtBody.RootElement.GetProperty("offlineAccessExpiresAt").GetDateTimeOffset();
        Assert.InRange(expiry - DateTimeOffset.UtcNow, TimeSpan.FromDays(60) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(60));
        byte[] renewed = Unprotect(account, caughtBody.RootElement.GetProperty("nextCursor").GetString()!);
        Assert.True(BinaryPrimitives.ReadInt64BigEndian(renewed.AsSpan(66, 8)) > started.UtcTicks);
        Assert.Equal("2", BinaryPrimitives.ReadInt64BigEndian(renewed.AsSpan(34, 8)).ToString(CultureInfo.InvariantCulture));
    }

    private IDataProtector Protector(Guid account) => factory.Services.GetRequiredService<IDataProtectionProvider>()
        .CreateProtector("Legivum.Sync.LibraryPull.v1", account.ToString("N"));
    private string Protect(Guid account, byte[] payload) => Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
        Protector(account).Protect(payload));
    private byte[] Unprotect(Guid account, string cursor) => Protector(account).Unprotect(
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(cursor));

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RestartPolicyShrinkAndExtension_RespectPersistentKeysAndDurableFloor()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        await SeedLibraryAsync(account);
        using HttpResponseMessage baseline = await GetAsync(client, cookie);
        using JsonDocument body = await ReadJsonAsync(baseline);
        string cursor = body.RootElement.GetProperty("nextCursor").GetString()!;
        byte[] payload = Unprotect(account, cursor);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(66, 8), DateTimeOffset.UtcNow.AddDays(-8).UtcTicks);
        string aged = Protect(account, payload);
        using (var restarted = factory.WithWebHostBuilder(builder => builder.UseSetting("LibrarySync:CursorLifetimeDays", "7")))
        using (HttpClient restartedClient = Client(restarted))
        {
            using HttpResponseMessage fresh = await GetAsync(restartedClient, cookie, "?cursor=" + cursor);
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
            using HttpResponseMessage stale = await GetAsync(restartedClient, cookie, "?cursor=" + aged);
            await AssertProblemAsync(stale, HttpStatusCode.Gone, "legivum.sync.cursor_stale");
        }
        // Stage a purged history boundary. The real cleanup/floor transaction
        // and policy expiry races are exercised by the PostgreSQL test suite.
        await ExecuteAsync("""
            DELETE FROM libraries.library_memberships WHERE account_id=@account;
            BEGIN;
            UPDATE libraries.account_library_sync_states SET purged_through_version=current_version WHERE account_id=@account;
            DELETE FROM libraries.library_change_journal WHERE account_id=@account;
            COMMIT;
            """, ("account", account));
        using var extended = factory.WithWebHostBuilder(builder => builder
            .UseSetting("LibrarySync:CursorLifetimeDays", "60").UseSetting("LibrarySync:RemovedRetentionDays", "65"));
        using HttpClient extendedClient = Client(extended);
        using HttpResponseMessage gap = await GetAsync(extendedClient, cookie, "?cursor=" + aged);
        await AssertProblemAsync(gap, HttpStatusCode.Gone, "legivum.sync.cursor_stale");
        using HttpResponseMessage newBaseline = await GetAsync(extendedClient, cookie);
        Assert.Equal(HttpStatusCode.OK, newBaseline.StatusCode);
        using JsonDocument newBody = await ReadJsonAsync(newBaseline);
        using HttpResponseMessage caughtUp = await GetAsync(extendedClient, cookie,
            "?cursor=" + newBody.RootElement.GetProperty("nextCursor").GetString());
        Assert.Equal(HttpStatusCode.OK, caughtUp.StatusCode);
        using JsonDocument caughtBody = await ReadJsonAsync(caughtUp);
        Assert.False(caughtBody.RootElement.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DefaultAndMaximumPages_AreBoundedAt100And500()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        await ExecuteAsync("""
            WITH created AS (
                INSERT INTO libraries.libraries(id,name,created_by_account_id,creation_request_id,created_at,updated_at)
                SELECT gen_random_uuid(),'Bounded API fixture',@account,gen_random_uuid(),now(),now()
                FROM generate_series(1,501) RETURNING id
            )
            INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
            SELECT @account,id,'Viewer',now() FROM created;
            """, ("account", account));
        using HttpResponseMessage defaults = await GetAsync(client, cookie);
        Assert.Equal(HttpStatusCode.OK, defaults.StatusCode);
        using JsonDocument defaultBody = await ReadJsonAsync(defaults);
        Assert.Equal(100, defaultBody.RootElement.GetProperty("items").GetArrayLength());
        using HttpResponseMessage maximum = await GetAsync(client, cookie, "?limit=500");
        using JsonDocument maximumBody = await ReadJsonAsync(maximum);
        Assert.Equal(500, maximumBody.RootElement.GetProperty("items").GetArrayLength());
        Assert.True(maximumBody.RootElement.GetProperty("hasMore").GetBoolean());
    }
}
