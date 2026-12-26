using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Legivum.BuildingBlocks.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    private const string ReadinessCheckName =
        "database-schema";

    private static readonly TimeSpan ReadinessTimeout =
        TimeSpan.FromSeconds(3);

    public static IServiceCollection AddLegivumPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString =
            DatabaseConnectionStringResolver.Resolve(configuration);

        services.AddSingleton<NpgsqlDataSource>(
            _ => NpgsqlDataSource.Create(
                WithoutUnaskedKerberos(connectionString)));
        services.AddDbContext<LegivumDbContext>(
            (serviceProvider, options) =>
                PersistenceOptions.Configure(
                    options,
                    serviceProvider.GetRequiredService<NpgsqlDataSource>()));
        services
            .AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>(
                ReadinessCheckName,
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready"],
                timeout: ReadinessTimeout);

        return services;
    }

    /// <summary>
    /// Npgsql tries Kerberos encryption before every first connection unless it
    /// is told not to. The image has no Kerberos library, so each program wrote
    /// "Cannot load library libgssapi_krb5.so.2" beside its real output. Whoever
    /// asks for that encryption still gets it.
    /// </summary>
    private static string WithoutUnaskedKerberos(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.GssEncryptionMode != GssEncryptionMode.Prefer ||
            Environment.GetEnvironmentVariable("PGGSSENCMODE") is not null)
        {
            return connectionString;
        }

        builder.GssEncryptionMode = GssEncryptionMode.Disable;
        return builder.ConnectionString;
    }
}
