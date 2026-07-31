using System.Net;

namespace Legivum.Host.Health;

// A dependency-free container health probe. The self-host runtime image ships
// only the ASP.NET runtime (no curl or wget), so the Docker healthcheck runs
// the Host executable itself with `--health-check`: it performs one loopback
// GET against `/health/ready` and maps the result to a process exit code.
internal static class HealthCheckCommand
{
    internal const string Flag = "--health-check";

    private const string ReadyPath = "/health/ready";
    private const int DefaultPort = 8080;

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);

    internal static bool IsRequested(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return Array.Exists(
            args,
            argument => string.Equals(argument, Flag, StringComparison.Ordinal));
    }

    // Derives the loopback readiness URL from an `ASPNETCORE_URLS` value. Only
    // the port matters; the wildcard bind host (`+`, `*`, `0.0.0.0`, `[::]`) is
    // always probed on `localhost`.
    internal static Uri ResolveProbeUrl(string? urls)
    {
        int port = ResolvePort(urls);
        return new Uri($"http://localhost:{port}{ReadyPath}");
    }

    internal static async Task<int> RunAsync(
        string? urls = null,
        CancellationToken cancellationToken = default)
    {
        urls ??= Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        var probeUrl = ResolveProbeUrl(urls);

        using var client = new HttpClient
        {
            Timeout = ProbeTimeout,
        };

        try
        {
            using var response = await client.GetAsync(
                probeUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            return response.StatusCode == HttpStatusCode.OK ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (OperationCanceledException)
        {
            return 1;
        }
    }

    private static int ResolvePort(string? urls)
    {
        if (string.IsNullOrWhiteSpace(urls))
        {
            return DefaultPort;
        }

        foreach (var rawEntry in urls.Split(
            ';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            const string scheme = "http://";
            if (!rawEntry.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var authority = rawEntry[scheme.Length..];
            int slash = authority.IndexOf('/', StringComparison.Ordinal);
            if (slash >= 0)
            {
                authority = authority[..slash];
            }

            int colon = authority.LastIndexOf(':');
            if (colon >= 0 &&
                colon < authority.Length - 1 &&
                int.TryParse(
                    authority[(colon + 1)..],
                    out int parsedPort) &&
                parsedPort is > 0 and <= 65535)
            {
                return parsedPort;
            }

            return DefaultPort;
        }

        return DefaultPort;
    }
}
