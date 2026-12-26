using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Migrator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Persistence.IntegrationTests;

// Not every version of Docker Compose starts the database before the migrator.
public sealed class DatabaseWaitTests
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Wait_WhenTheDatabaseComesUpLate_GoesOnOnceItIsThere()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        int port = FreePort();
        string password = Guid.NewGuid().ToString("N");
        await using ServiceProvider provider = BuildProvider(
            $"Host=127.0.0.1;Port={port};Database=legivum;Username=legivum_test;Password={password}");

        Task waiting = MigrationRunner.WaitForDatabaseAsync(
            provider,
            TimeSpan.FromMinutes(2),
            timeout.Token);
        await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
        Assert.False(waiting.IsCompleted);

        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithPortBinding(port, 5432)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(password)
            .Build();
        await database.StartAsync(timeout.Token);

        await waiting;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Wait_WhenThePasswordIsWrong_FailsAtOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var database = new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await database.StartAsync(timeout.Token);
        await using ServiceProvider provider = BuildProvider(
            new NpgsqlConnectionStringBuilder(database.GetConnectionString())
            {
                Password = "not-the-password",
            }.ConnectionString);

        var clock = Stopwatch.StartNew();
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => MigrationRunner.WaitForDatabaseAsync(
                provider,
                TimeSpan.FromMinutes(2),
                timeout.Token));

        Assert.Equal(PostgresErrorCodes.InvalidPassword, refused.SqlState);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
    }

    // Until its container runs, the database's name is not known either.
    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("127.0.0.1")]
    [InlineData("database.invalid")]
    public async Task Wait_WhenNoDatabaseComes_GivesUpAfterItsPatience(string host)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using ServiceProvider provider = BuildProvider(
            $"Host={host};Port={FreePort()};Database=legivum;Username=legivum_test;Password=unused");
        TimeSpan patience = TimeSpan.FromSeconds(3);

        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<NpgsqlException>(
            () => MigrationRunner.WaitForDatabaseAsync(provider, patience, timeout.Token));

        Assert.True(clock.Elapsed >= patience, $"Waited only {clock.Elapsed}.");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLegivumPersistence(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Database"] = connectionString,
                    })
                .Build());
        return services.BuildServiceProvider();
    }
}
