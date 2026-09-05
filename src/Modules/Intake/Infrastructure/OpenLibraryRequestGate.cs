namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class OpenLibraryRequestGate(TimeSpan minimumInterval) : IDisposable
{
    private readonly SemaphoreSlim mutex = new(1, 1);
    private DateTimeOffset nextRequestAt = DateTimeOffset.MinValue;

    internal static OpenLibraryRequestGate OneRequestPerSecond() =>
        new(TimeSpan.FromSeconds(1));

    internal static OpenLibraryRequestGate UnthrottledForTests() =>
        new(TimeSpan.Zero);

    internal async Task WaitAsync(CancellationToken cancellationToken)
    {
        await mutex.WaitAsync(cancellationToken);
        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            TimeSpan delay = nextRequestAt - now;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
                now = DateTimeOffset.UtcNow;
            }
            nextRequestAt = now + minimumInterval;
        }
        finally
        {
            mutex.Release();
        }
    }

    public void Dispose() => mutex.Dispose();
}
