using Legivum.BuildingBlocks.Persistence;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Intake.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class IdentityAccessWebApplicationFactory
    : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string PostgreSqlImage = "postgres:18.4-alpine";
    private readonly PostgreSqlContainer _database =
        new PostgreSqlBuilder(PostgreSqlImage)
            .WithDatabase("legivum")
            .WithUsername("legivum_test")
            .WithPassword($"api-secret-{Guid.NewGuid():N}")
            .Build();
    private readonly OverridableIsbnMetadataProvider intakeProvider = new();

    public string ConnectionString => _database.GetConnectionString();

    public IIsbnMetadataProvider IntakeProviderOverride
    {
        set => intakeProvider.Inner = value;
    }

    public async ValueTask InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await _database.StartAsync(timeout.Token);
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LegivumDbContext>();
        await context.Database.MigrateAsync(timeout.Token);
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
        // The fixed runtime key-ring path is not writable in tests and cannot be
        // redirected through configuration. Override the persistence target
        // through the test-services composition seam, which re-runs
        // PersistKeysToFileSystem after the production default and therefore wins.
        builder.ConfigureTestServices(services =>
        {
            services
                .AddDataProtection()
                .PersistKeysToFileSystem(
                    new DirectoryInfo(
                        Path.Combine(
                            Path.GetTempPath(),
                            $"legivum-dp-tests-{Guid.NewGuid():N}")));
            services.RemoveAll<IIsbnMetadataProvider>();
            services.AddSingleton<IIsbnMetadataProvider>(intakeProvider);
        });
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
