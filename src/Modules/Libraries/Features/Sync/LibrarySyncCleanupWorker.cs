using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Legivum.Modules.Libraries.Features.Sync;

internal sealed partial class LibrarySyncCleanupWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<LibrarySyncCleanupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(InitialDelay, timeProvider, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<LibrarySyncCleanupService>();
                LibrarySyncCleanupResult result = await cleanup.RunBatchAsync(stoppingToken);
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
        EventId = 4301,
        Level = LogLevel.Information,
        Message = "Library sync cleanup completed with {DeletedCount} deletions and batch limit {BatchLimit}.")]
    private partial void CleanupCompleted(int deletedCount, int batchLimit);

    [LoggerMessage(
        EventId = 4302,
        Level = LogLevel.Error,
        Message = "Library sync cleanup failed.")]
    private partial void CleanupFailed(Exception exception);
}
