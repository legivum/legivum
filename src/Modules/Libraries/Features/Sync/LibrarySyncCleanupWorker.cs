using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Legivum.Modules.Libraries.Features.Sync;

internal sealed partial class LibrarySyncCleanupWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<LibrarySyncCleanupWorker> logger) : BackgroundService
{
    private Guid? resume;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                budget.CancelAfter(TimeSpan.FromSeconds(30));
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                LibrarySyncCleanupProgress progress = await scope.ServiceProvider.GetRequiredService<LibrarySyncRetention>()
                    .RunBatchAsync(resume, clock.GetUtcNow(), budget.Token);
                resume = progress.Resume;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { LogBudget(logger); }
            catch (Exception)
            {
                // Database exceptions may contain SQL parameters or connection details.
                LogFailure(logger);
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Library sync maintenance exceeded its budget.")]
    private static partial void LogBudget(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Library sync maintenance failed; committed work will retry on the next tick.")]
    private static partial void LogFailure(ILogger logger);
}
