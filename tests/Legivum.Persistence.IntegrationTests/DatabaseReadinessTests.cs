using System.Diagnostics;
using System.Net;
using Legivum.Host;
using Legivum.Migrator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

public sealed class DatabaseReadinessTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Readiness_AcrossSchemaStates_ReportsExactCompatibilityAndCancelsBlockedIo()
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromMinutes(2));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();

        await database.StartAsync(timeout.Token);
        await using var app = BuildApplication(
            database.GetConnectionString());
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            await AssertReadinessAsync(
                client,
                HttpStatusCode.ServiceUnavailable,
                """{"status":"unhealthy"}""",
                timeout.Token);

            await MigrationRunner.RunAsync(
                app.Services,
                timeout.Token);

            await AssertReadinessAsync(
                client,
                HttpStatusCode.OK,
                """{"status":"healthy"}""",
                timeout.Token);

            HttpResponseMessage[] concurrentResponses =
                await Task.WhenAll(
                    Enumerable.Range(0, 4)
                        .Select(
                            _ => client.GetAsync(
                                "/health/ready",
                                timeout.Token)));
            try
            {
                Assert.All(
                    concurrentResponses,
                    response => Assert.Equal(
                        HttpStatusCode.OK,
                        response.StatusCode));
            }
            finally
            {
                foreach (var response in concurrentResponses)
                {
                    response.Dispose();
                }
            }

            await ExecuteNonQueryAsync(
                database.GetConnectionString(),
                """
                INSERT INTO operations."__EFMigrationsHistory"
                    ("MigrationId", "ProductVersion")
                VALUES
                    ('99999999999999_FutureMigrationCanary', '10.0.4');
                """,
                timeout.Token);

            await AssertReadinessAsync(
                client,
                HttpStatusCode.ServiceUnavailable,
                """{"status":"unhealthy"}""",
                timeout.Token);

            await ExecuteNonQueryAsync(
                database.GetConnectionString(),
                """
                DELETE FROM operations."__EFMigrationsHistory"
                WHERE "MigrationId" = '99999999999999_FutureMigrationCanary';
                """,
                timeout.Token);

            await using var lockConnection = new NpgsqlConnection(
                database.GetConnectionString());
            await lockConnection.OpenAsync(timeout.Token);
            await using var lockTransaction =
                await lockConnection.BeginTransactionAsync(timeout.Token);
            await using var lockCommand = new NpgsqlCommand(
                """
                LOCK TABLE operations."__EFMigrationsHistory"
                IN ACCESS EXCLUSIVE MODE;
                """,
                lockConnection,
                lockTransaction);
            await lockCommand.ExecuteNonQueryAsync(timeout.Token);

            var stopwatch = Stopwatch.StartNew();
            await AssertReadinessAsync(
                client,
                HttpStatusCode.ServiceUnavailable,
                """{"status":"unhealthy"}""",
                timeout.Token);
            stopwatch.Stop();

            Assert.InRange(
                stopwatch.Elapsed,
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(8));

            await lockTransaction.RollbackAsync(timeout.Token);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    private static WebApplication BuildApplication(
        string connectionString) =>
        HostApplication.Build(
        [
            "--environment=Production",
            "--urls=http://127.0.0.1:0",
            $"--ConnectionStrings:Database={connectionString}",
        ]);

    private static async Task<HttpClient> StartAsync(
        WebApplication app,
        CancellationToken cancellationToken)
    {
        await app.StartAsync(cancellationToken);

        var server = app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>();
        var address = Assert.Single(addresses?.Addresses ?? []);

        return new HttpClient
        {
            BaseAddress = new Uri(address),
        };
    }

    private static async Task AssertReadinessAsync(
        HttpClient client,
        HttpStatusCode expectedStatus,
        string expectedBody,
        CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(
            "/health/ready",
            cancellationToken);
        string body = await response.Content.ReadAsStringAsync(
            cancellationToken);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectedBody, body);
        Assert.Equal(
            "application/json; charset=utf-8",
            response.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            expectedBody.Length,
            response.Content.Headers.ContentLength);
    }

    private static async Task ExecuteNonQueryAsync(
        string connectionString,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            commandText,
            connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
