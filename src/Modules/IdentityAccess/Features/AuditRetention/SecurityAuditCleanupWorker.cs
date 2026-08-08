using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Legivum.Modules.IdentityAccess.Features.AuditRetention;

internal sealed partial class SecurityAuditCleanupWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<SecurityAuditCleanupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(InitialDelay, timeProvider, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                var cleanup = scope.ServiceProvider
                    .GetRequiredService<SecurityAuditCleanupService>();
                SecurityAuditCleanupResult result = await cleanup.RunBatchAsync(stoppingToken);
                CleanupCompleted(result.DeletedCount, result.BatchLimit);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                CleanupFailed(exception);
            }

            await Task.Delay(Interval, timeProvider, stoppingToken);
        }
    }

    [LoggerMessage(
        EventId = 4101,
        Level = LogLevel.Information,
        Message = "Security audit cleanup completed with {DeletedCount} deletions and batch limit {BatchLimit}.")]
    private partial void CleanupCompleted(int deletedCount, int batchLimit);

    [LoggerMessage(
        EventId = 4102,
        Level = LogLevel.Error,
        Message = "Security audit cleanup failed.")]
    private partial void CleanupFailed(Exception exception);
}
