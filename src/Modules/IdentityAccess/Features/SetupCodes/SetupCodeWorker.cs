using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Legivum.Modules.IdentityAccess.Features.SetupCodes;

/// <summary>
/// Keeps a working setup code in the file until the first account exists, then
/// takes the file away. The code itself is never logged.
/// </summary>
internal sealed partial class SetupCodeWorker(
    SetupCodeFile file,
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    ILogger<SetupCodeWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool failing = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                SetupCodeIssuer issuer = scope.ServiceProvider.GetRequiredService<SetupCodeIssuer>();
                if (!await issuer.RefreshAsync(file, stoppingToken))
                {
                    file.Delete();
                    return;
                }

                failing = false;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The database may still be starting, or the folder may not be
                // writable. Say it once, not every ten seconds.
                if (!failing)
                {
                    LogFailure(logger, exception.GetType().Name);
                }

                failing = true;
            }

            try
            {
                await Task.Delay(Interval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The setup code file could not be kept up to date ({Reason}). Trying again.")]
    private static partial void LogFailure(ILogger logger, string reason);
}
