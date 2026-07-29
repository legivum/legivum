using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Legivum.BuildingBlocks.Persistence;

internal sealed class DatabaseReadinessHealthCheck(
    IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider
                .GetRequiredService<LegivumDbContext>();

            var knownMigrations = dbContext.Database
                .GetMigrations()
                .ToHashSet(StringComparer.Ordinal);
            var appliedMigrations =
                (await dbContext.Database.GetAppliedMigrationsAsync(
                    cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

            return knownMigrations.SetEquals(appliedMigrations)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy();
        }
        catch (OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
        catch (DbException)
        {
            return HealthCheckResult.Unhealthy();
        }
        catch (InvalidOperationException)
        {
            return HealthCheckResult.Unhealthy();
        }
        catch (TimeoutException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
