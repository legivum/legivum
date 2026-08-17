using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SharedCatalogSearchIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Search_IsAuthenticatedBoundedSharedOnlyAndDeterministic()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        string cookie = await CompleteSetupAsync(client, factory, timeout.Token);
        await SeedCatalogAsync(factory.ConnectionString, timeout.Token);

        using HttpResponseMessage anonymous = await GetAsync(
            client,
            "/api/v1/catalog/editions?query=Republic",
            cookie: string.Empty,
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        Assert.True(anonymous.Headers.CacheControl?.NoStore);

        using HttpResponseMessage prefix = await GetAsync(
            client,
            "/api/v1/catalog/editions?query=%20rePUBLIC%20&limit=1",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, prefix.StatusCode);
        Assert.True(prefix.Headers.CacheControl?.NoStore);
        string prefixJson = await prefix.Content.ReadAsStringAsync(timeout.Token);
        Assert.DoesNotContain("LOCAL_LIBRARY_CANARY", prefixJson, StringComparison.Ordinal);
        Assert.DoesNotContain("libraryId", prefixJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("catalogEntryId", prefixJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("copy", prefixJson, StringComparison.OrdinalIgnoreCase);
        using JsonDocument prefixBody = JsonDocument.Parse(prefixJson);
        JsonElement prefixItem = Assert.Single(
            prefixBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(
            Guid.Parse("30000000-0000-0000-0000-000000000201"),
            prefixItem.GetProperty("sharedEditionId").GetGuid());
        Assert.Equal("Republic", prefixItem.GetProperty("title").GetString());
        Assert.Equal("A dialogue", prefixItem.GetProperty("subtitle").GetString());
        Assert.Equal("9780306406157", prefixItem.GetProperty("isbn").GetString());
        Assert.Equal("Print", prefixItem.GetProperty("format").GetString());
        Assert.Equal(
            ["Plato"],
            prefixItem.GetProperty("authors").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal(
            ["Translator"],
            prefixItem.GetProperty("translators").EnumerateArray()
                .Select(value => value.GetString()));

        using HttpResponseMessage isbn = await GetAsync(
            client,
            "/api/v1/catalog/editions?query=9780306406157&limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, isbn.StatusCode);
        using JsonDocument isbnBody = await ReadJsonAsync(isbn, timeout.Token);
        Assert.Equal(
            Guid.Parse("30000000-0000-0000-0000-000000000201"),
            Assert.Single(isbnBody.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("sharedEditionId")
                .GetGuid());

        using HttpResponseMessage empty = await GetAsync(
            client,
            "/api/v1/catalog/editions?query=Absent",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using JsonDocument emptyBody = await ReadJsonAsync(empty, timeout.Token);
        Assert.Empty(emptyBody.RootElement.GetProperty("items").EnumerateArray());

        foreach (string invalidTarget in new[]
        {
            "/api/v1/catalog/editions?query=a",
            "/api/v1/catalog/editions?query=Republic&limit=0",
            "/api/v1/catalog/editions?query=Republic&limit=21",
        })
        {
            using HttpResponseMessage invalid = await GetAsync(
                client,
                invalidTarget,
                cookie,
                timeout.Token);
            await AssertProblemAsync(
                invalid,
                HttpStatusCode.BadRequest,
                "legivum.catalog.search_invalid",
                timeout.Token);
        }
    }

    private static async Task<string> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "CatalogSearcher",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
    }

    private static async Task SeedCatalogAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            SELECT
                '30000000-0000-0000-0000-000000000901',
                'LOCAL_LIBRARY_CANARY', completed_by_account_id,
                '30000000-0000-0000-0000-000000000902', NOW(), NOW()
            FROM identity.instance_setup
            WHERE id = 1;

            INSERT INTO catalog.works
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            VALUES
                ('30000000-0000-0000-0000-000000000101', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000102', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000103', 'Library',
                 '30000000-0000-0000-0000-000000000901',
                 '30000000-0000-0000-0000-000000000901', 'Manual', NOW(), NOW());

            INSERT INTO catalog.editions
                (id, work_id, scope, owner_library_id, scope_key, provenance,
                 printed_title, subtitle, format, created_at, updated_at)
            VALUES
                ('30000000-0000-0000-0000-000000000201',
                 '30000000-0000-0000-0000-000000000101', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual',
                 'Republic', 'A dialogue', 'Print', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000202',
                 '30000000-0000-0000-0000-000000000102', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual',
                 'Republic Extended', NULL, 'EBook', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000203',
                 '30000000-0000-0000-0000-000000000103', 'Library',
                 '30000000-0000-0000-0000-000000000901',
                 '30000000-0000-0000-0000-000000000901', 'Manual',
                 'Republic LOCAL_LIBRARY_CANARY', NULL, 'Print', NOW(), NOW());

            INSERT INTO catalog.edition_identifiers (edition_id, scope_key, type, value)
            VALUES
                ('30000000-0000-0000-0000-000000000201',
                 '00000000-0000-0000-0000-000000000000', 'Isbn13', '9780306406157');

            INSERT INTO catalog.contributors
                (id, scope, owner_library_id, scope_key, provenance, created_at, updated_at)
            VALUES
                ('30000000-0000-0000-0000-000000000301', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual', NOW(), NOW()),
                ('30000000-0000-0000-0000-000000000302', 'Shared', NULL,
                 '00000000-0000-0000-0000-000000000000', 'Manual', NOW(), NOW());

            INSERT INTO catalog.contributor_names
                (id, contributor_id, scope_key, display_name, is_preferred, position)
            VALUES
                ('30000000-0000-0000-0000-000000000401',
                 '30000000-0000-0000-0000-000000000301',
                 '00000000-0000-0000-0000-000000000000', 'Plato', TRUE, 0),
                ('30000000-0000-0000-0000-000000000402',
                 '30000000-0000-0000-0000-000000000302',
                 '00000000-0000-0000-0000-000000000000', 'Translator', TRUE, 0);

            INSERT INTO catalog.work_contributions
                (work_id, contributor_id, scope_key, role, credited_as, position)
            VALUES
                ('30000000-0000-0000-0000-000000000101',
                 '30000000-0000-0000-0000-000000000301',
                 '00000000-0000-0000-0000-000000000000', 'Author', 'Plato', 0);

            INSERT INTO catalog.edition_contributions
                (edition_id, contributor_id, scope_key, role, credited_as, position)
            VALUES
                ('30000000-0000-0000-0000-000000000201',
                 '30000000-0000-0000-0000-000000000302',
                 '00000000-0000-0000-0000-000000000000', 'Translator', 'Translator', 0);
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string target,
        string cookie,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        if (cookie.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(expectedCode, body.RootElement.GetProperty("code").GetString());
    }
}
