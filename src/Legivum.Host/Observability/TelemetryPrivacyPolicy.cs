using System.Collections.Frozen;

namespace Legivum.Host.Observability;

internal static class TelemetryPrivacyPolicy
{
    internal static readonly FrozenSet<string>
        SensitiveAttributeNames =
            new[]
            {
                "aspnetcore.request.path",
                "client.address",
                "enduser.id",
                "exception.message",
                "exception.stacktrace",
                "http.host",
                "http.target",
                "http.url",
                "http.user_agent",
                "net.host.name",
                "net.host.port",
                "net.peer.ip",
                "network.peer.address",
                "server.address",
                "server.port",
                "url.full",
                "url.path",
                "url.query",
                "user_agent.original",
            }
            .ToFrozenSet(StringComparer.Ordinal);

    internal static bool IsSensitiveAttribute(string name) =>
        SensitiveAttributeNames.Contains(name) ||
        name.StartsWith(
            "http.request.header.",
            StringComparison.Ordinal) ||
        name.StartsWith(
            "http.response.header.",
            StringComparison.Ordinal);
}
