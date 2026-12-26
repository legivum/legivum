using System.Net;
using Legivum.BuildingBlocks.Persistence;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.Intake.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class IdentityAccessWebApplicationFactory
    : WebApplicationFactory<Program>, IAsyncLifetime
{
    internal const string TestAddressHeader = "X-Test-Address";
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword($"api-secret-{Guid.NewGuid():N}")
            .Build();
    private readonly OverridableIsbnMetadataProvider intakeProvider = new();
    private readonly CapturingLoggerProvider logSink = new();

    // A deployment has one persistent key ring. Every host this factory builds —
    // including WithWebHostBuilder variants over the same database — shares it,
    // so key material one host protected stays readable by the next.
    private readonly string dataProtectionKeyRing = Path.Combine(
        Path.GetTempPath(),
        $"legivum-dp-tests-{Guid.NewGuid():N}");
    private readonly string coverStorageRoot = Path.Combine(
        Path.GetTempPath(),
        $"legivum-cover-tests-{Guid.NewGuid():N}");

    public string ConnectionString => _database.GetConnectionString();

    // Lets a test prove that a code path wrote no credential material to the
    // log pipeline. Reading is a snapshot; the sink stays writable.
    public CapturedLogSink CapturedLogs => logSink.Sink;

    // Stands in for the web servers of assistants; tests never fetch anything.
    internal StubClientMetadataSource ClientDocuments { get; } = new();

    public IIsbnMetadataProvider IntakeProviderOverride
    {
        set => intakeProvider.Inner = value;
    }

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(coverStorageRoot);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await _database.StartAsync(timeout.Token);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        await context.Database.MigrateAsync(timeout.Token);
        // Mirrors production start-up order: the one-shot migrator registers
        // the native client before the host serves a request. The host
        // establishes its own token protection key set on first use.
        await Services.EnsureNativeClientAsync(timeout.Token);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }

    public async Task<string> IssueSetupCredentialAsync(
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var issuer = scope.ServiceProvider.GetRequiredService<ISetupLinkIssuer>();
        SetupLinkCredential credential = await issuer.IssueAsync(cancellationToken);
        return $"v{credential.Version}.{credential.Token}";
    }

    public async Task ExpireSetupCredentialAsync(
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE identity.instance_setup
            SET credential_expires_at = NOW() - INTERVAL '1 second'
            WHERE id = 1;
            """;
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Database", ConnectionString);
        builder.UseSetting(
            CanonicalOriginPolicy.ConfigurationKey,
            "https://library.example");
        builder.UseSetting("Media:RootPath", coverStorageRoot);
        // Tests never ask real book catalogues.
        builder.UseSetting("Intake:OpenLibrary:Enabled", "false");
        builder.UseSetting("Intake:TurkishUnionCatalog:Enabled", "false");
        // The fixed runtime key-ring path is not writable in tests and cannot be
        // redirected through configuration. Override the persistence target
        // through the test-services composition seam, which re-runs
        // PersistKeysToFileSystem after the production default and therefore wins.
        builder.ConfigureTestServices(services =>
        {
            services
                .AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyRing));
            services.RemoveAll<IIsbnMetadataProvider>();
            services.AddSingleton<IIsbnMetadataProvider>(intakeProvider);
            services.AddSingleton<IStartupFilter, TestAddressFilter>();
            services.RemoveAll<IClientMetadataSource>();
            services.AddSingleton<IClientMetadataSource>(ClientDocuments);
        });
        // Verbose logging is requested on purpose so a secret-leak assertion is
        // meaningful, and the sink observes exactly what the host's own filters
        // let through. Console output is replaced by the sink to keep the suite
        // readable; the JSON console format is covered by the foundation tests.
        builder.UseSetting("Logging:LogLevel:Default", "Debug");
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddProvider(logSink);
        });
    }

    // Password attempts are limited per account and address. A test that needs
    // many sign-ins names a new address for each instead of waiting.
    private sealed class TestAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(static (context, following) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[TestAddressHeader], out IPAddress? address))
                {
                    context.Connection.RemoteIpAddress = address;
                }
                return following(context);
            });
            next(app);
        };
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        internal CapturedLogSink Sink { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            new CapturingLogger(categoryName, Sink);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(string category, CapturedLogSink sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            sink.Add($"{logLevel}|{category}|{formatter(state, exception)}|{exception}");
        }
    }

    private sealed class OverridableIsbnMetadataProvider : IIsbnMetadataProvider
    {
        private IIsbnMetadataProvider inner = new UnavailableIsbnMetadataProvider();

        internal IIsbnMetadataProvider Inner
        {
            set => Volatile.Write(ref inner, value);
        }

        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken) =>
            Volatile.Read(ref inner).LookupAsync(canonicalIsbn, cancellationToken);
    }

    private sealed class UnavailableIsbnMetadataProvider : IIsbnMetadataProvider
    {
        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken) =>
            Task.FromResult(IsbnMetadataProviderResult.Unavailable());
    }
}

public sealed class CapturedLogSink
{
    private readonly Lock gate = new();
    private readonly List<string> entries = [];

    public void Add(string entry)
    {
        lock (gate)
        {
            entries.Add(entry);
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (gate)
        {
            return [.. entries];
        }
    }
}
