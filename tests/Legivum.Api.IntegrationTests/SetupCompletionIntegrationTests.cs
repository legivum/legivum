using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SetupCompletionIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string PasswordCanary = "correct horse battery staple 2026";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CompleteSetup_AcrossInvalidExpiredConcurrentAndReplay_IsAtomicAndSecretSafe()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            // Models TLS termination: TestServer sees HTTP while the canonical
            // browser origin is HTTPS. Forwarded is intentionally untrusted.
            BaseAddress = new Uri("http://localhost"),
            HandleCookies = false,
        });

        using HttpResponseMessage malformed = await CompleteAsync(
            client,
            "v1.not-valid-base64!",
            "Admin",
            timeout.Token);
        await AssertSetupFailureAsync(malformed, timeout.Token);

        string expiredCredential = await factory.IssueSetupCredentialAsync(timeout.Token);
        await factory.ExpireSetupCredentialAsync(timeout.Token);
        using HttpResponseMessage expired = await CompleteAsync(
            client,
            expiredCredential,
            "Admin",
            timeout.Token);
        await AssertSetupFailureAsync(expired, timeout.Token);

        string activeCredential = await factory.IssueSetupCredentialAsync(timeout.Token);
        Task<HttpResponseMessage>[] attempts =
        [
            CompleteAsync(client, activeCredential, "FirstAdmin", timeout.Token),
            CompleteAsync(client, activeCredential, "SecondAdmin", timeout.Token),
        ];
        HttpResponseMessage[] responses = await Task.WhenAll(attempts);
        try
        {
            HttpResponseMessage success = Assert.Single(
                responses,
                response => response.StatusCode == HttpStatusCode.OK);
            HttpResponseMessage rejected = Assert.Single(
                responses,
                response => response.StatusCode == HttpStatusCode.BadRequest);
            await AssertSetupFailureAsync(rejected, timeout.Token);

            using JsonDocument body = Assert.IsType<JsonDocument>(
                await success.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token));
            string? winningUsername = body.RootElement.GetProperty("username").GetString();
            Assert.True(winningUsername is "FirstAdmin" or "SecondAdmin");
            Assert.True(body.RootElement.GetProperty("isInstanceAdmin").GetBoolean());

            string setCookie = Assert.Single(
                success.Headers.GetValues("Set-Cookie"),
                value => value.StartsWith("legivum_session=", StringComparison.Ordinal));
            Assert.Contains("legivum_session=v1.", setCookie, StringComparison.Ordinal);
            Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
            string sessionToken = ReadCookieToken(setCookie);
            await AssertCommittedStateAsync(
                winningUsername!,
                sessionToken,
                factory.ConnectionString,
                timeout.Token);
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }

        using HttpResponseMessage replay = await CompleteAsync(
            client,
            activeCredential,
            "ReplayAdmin",
            timeout.Token);
        await AssertSetupFailureAsync(replay, timeout.Token);
        string replayDisclosure = await replay.Content.ReadAsStringAsync(timeout.Token);
        Assert.DoesNotContain(activeCredential, replayDisclosure, StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordCanary, replayDisclosure, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client,
        string credential,
        string username,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/setup/complete")
        {
            Content = JsonContent.Create(new
            {
                credential,
                username,
                password = PasswordCanary,
            }),
        };
        request.Headers.TryAddWithoutValidation("Forwarded", "for=203.0.113.7;proto=http");
        return client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertSetupFailureAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        using JsonDocument body = Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
        Assert.Equal(
            "legivum.identity.setup_invalid",
            body.RootElement.GetProperty("code").GetString());
        Assert.False(body.RootElement.TryGetProperty("credential", out _));
    }

    private static string ReadCookieToken(string setCookie)
    {
        string pair = setCookie.Split(';', 2)[0];
        string value = pair[(pair.IndexOf('=') + 1)..];
        Assert.StartsWith("v1.", value, StringComparison.Ordinal);
        return value["v1.".Length..];
    }

    private static async Task AssertCommittedStateAsync(
        string expectedUsername,
        string sessionToken,
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT a.username, a.is_instance_admin,
                   c.password_hash, c.hash_algorithm, c.hash_version,
                   s.token_hash,
                   i.status, i.credential_hash, i.completed_by_account_id = a.id
            FROM identity.accounts AS a
            JOIN identity.local_credentials AS c ON c.account_id = a.id
            JOIN identity.web_sessions AS s ON s.account_id = a.id
            CROSS JOIN identity.instance_setup AS i;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.Equal(expectedUsername, reader.GetString(0));
        Assert.True(reader.GetBoolean(1));
        string passwordHash = reader.GetString(2);
        Assert.NotEqual(PasswordCanary, passwordHash);
        Assert.DoesNotContain(PasswordCanary, passwordHash, StringComparison.Ordinal);
        AssertIdentityV3HashPolicy(passwordHash);
        Assert.Equal("AspNetIdentityV3-PBKDF2-SHA512", reader.GetString(3));
        Assert.Equal(1, reader.GetInt32(4));
        byte[] expectedSessionHash = SHA256.HashData(
            WebEncoders.Base64UrlDecode(sessionToken));
        Assert.Equal(expectedSessionHash, reader.GetFieldValue<byte[]>(5));
        Assert.Equal("Completed", reader.GetString(6));
        Assert.True(reader.IsDBNull(7));
        Assert.True(reader.GetBoolean(8));
        Assert.False(await reader.ReadAsync(cancellationToken));
    }

    private static void AssertIdentityV3HashPolicy(string passwordHash)
    {
        byte[] payload = Convert.FromBase64String(passwordHash);
        Assert.True(payload.Length > 13);
        Assert.Equal(0x01, payload[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(1, 4)));
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5, 4)));
        Assert.True(BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(9, 4)) >= 16);
    }
}
