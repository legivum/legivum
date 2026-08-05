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
    private const int DefaultHttpPort = 80;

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

    // Scans the `ASPNETCORE_URLS` entries for the first usable `http://` bind.
    // A malformed http entry (missing host, or an out-of-range/non-numeric
    // port) is skipped so a later valid entry can still win; only when no
    // usable http entry exists at all does the Host default (8080) apply. An
    // http entry without an explicit port resolves to the http default (80).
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

            if (!TrySplitAuthority(authority, out var host, out var portText))
            {
                // The authority is malformed; keep scanning later entries.
                continue;
            }

            if (host.Length == 0)
            {
                continue;
            }

            if (portText is null)
            {
                // A scheme-only authority (no explicit port) uses http's 80.
                return DefaultHttpPort;
            }

            if (int.TryParse(portText, out int parsedPort) &&
                parsedPort is > 0 and <= 65535)
            {
                return parsedPort;
            }

            // A present but invalid port is malformed; keep scanning.
        }

        return DefaultPort;
    }

    // Splits an authority into host and optional port, honouring bracketed
    // IPv6 literals such as `[::]:8080`. Returns false when the authority is
    // structurally malformed (e.g. an unterminated bracket).
    private static bool TrySplitAuthority(
        string authority,
        out string host,
        out string? portText)
    {
        host = string.Empty;
        portText = null;

        if (authority.Length == 0)
        {
            return false;
        }

        if (authority[0] == '[')
        {
            int end = authority.IndexOf(']', StringComparison.Ordinal);
            if (end < 0)
            {
                return false;
            }

            host = authority[..(end + 1)];
            var rest = authority[(end + 1)..];
            if (rest.Length == 0)
            {
                portText = null;
                return true;
            }

            if (rest[0] != ':')
            {
                return false;
            }

            portText = rest[1..];
            return true;
        }

        int colon = authority.LastIndexOf(':');
        if (colon < 0)
        {
            host = authority;
            portText = null;
            return true;
        }

        host = authority[..colon];
        portText = authority[(colon + 1)..];
        return true;
    }
}
